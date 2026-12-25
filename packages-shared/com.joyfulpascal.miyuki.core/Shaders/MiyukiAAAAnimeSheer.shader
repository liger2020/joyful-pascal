Shader "JoyfulPascal/AAAAnimeSheer"
{
    Properties
    {
        _Color ("Base Color", Color) = (1, 1, 1, 1)
        _MainTex ("Base Map", 2D) = "white" {}
        _ShadeColor ("Shade Color", Color) = (0.78, 0.88, 0.96, 1)
        _ShadeTex ("Shade Map", 2D) = "white" {}
        _Cutoff ("Depth Prepass Alpha Cutoff", Range(0.01, 0.5)) = 0.04
        _ShadingShiftFactor ("Shading Shift", Range(-1, 1)) = -0.05
        _ShadingToonyFactor ("Shading Toony", Range(0, 1)) = 0.76
        _GiEqualization ("GI Equalization", Range(0, 1)) = 0.45
        _RimColor ("Rim Color", Color) = (0.55, 0.88, 0.96, 1)
        _RimFresnelPower ("Rim Fresnel Power", Range(1, 16)) = 3.8
        _MiyukiFabricTint ("Live Fabric Tint", Color) = (1, 1, 1, 1)
        _MiyukiFabricShadeTint ("Live Fabric Shade Tint", Color) = (1, 1, 1, 1)
        _MiyukiFabricWeaveMode ("Live Fabric Weave Mode", Range(0, 4)) = 0.0
        _MiyukiFabricWeaveScale ("Live Fabric Weave UV Scale", Range(4, 96)) = 24.0
        _MiyukiFabricWeaveStrength ("Live Fabric Weave Strength", Range(0, 1)) = 0.0
        _MiyukiFabricSheen ("Live Fabric Sheen", Range(0, 1)) = 0.0
        _MiyukiFabricMetallicBoost ("Live Fabric Metallic Boost", Range(0, 1)) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        // Pass 1: Depth Prepass (ColorMask 0, ZWrite On) eliminates rectangular waist/cuff self-overdraw seams
        Pass
        {
            Name "SheerDepthPrepass"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Off
            ColorMask 0
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vertPre
            #pragma fragment fragPre
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _ShadeColor;
                half _Cutoff;
                half _ShadingShiftFactor;
                half _ShadingToonyFactor;
                half _GiEqualization;
                half4 _RimColor;
                half _RimFresnelPower;
                half4 _MiyukiFabricTint;
                half4 _MiyukiFabricShadeTint;
                half _MiyukiFabricWeaveMode;
                half _MiyukiFabricWeaveScale;
                half _MiyukiFabricWeaveStrength;
                half _MiyukiFabricSheen;
                half _MiyukiFabricMetallicBoost;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vertPre(Attributes input)
            {
                Varyings o; UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = TRANSFORM_TEX(input.uv, _MainTex);
                return o;
            }

            half4 fragPre(Varyings input) : SV_Target
            {
                half a = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).a * _Color.a;
                clip(a - _Cutoff);
                return 0;
            }
            ENDHLSL
        }

        // Pass 2: Lit Translucent Pass (ZTest Equal) shades only the frontmost sheer layer
        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            ZTest Equal

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "./MiyukiCharacterCommon.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_ShadeTex);
            SAMPLER(sampler_ShadeTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _ShadeColor;
                half _Cutoff;
                half _ShadingShiftFactor;
                half _ShadingToonyFactor;
                half _GiEqualization;
                half4 _RimColor;
                half _RimFresnelPower;
                half4 _MiyukiFabricTint;
                half4 _MiyukiFabricShadeTint;
                half _MiyukiFabricWeaveMode;
                half _MiyukiFabricWeaveScale;
                half _MiyukiFabricWeaveStrength;
                half _MiyukiFabricSheen;
                half _MiyukiFabricMetallicBoost;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 viewDirWS : TEXCOORD3;
                float fogCoord : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings o; UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                o.pos = posInputs.positionCS;
                o.positionWS = posInputs.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.viewDirWS = GetWorldSpaceViewDir(posInputs.positionWS);
                o.uv = TRANSFORM_TEX(input.uv, _MainTex);
                o.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                return o;
            }

            half4 frag(Varyings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                half4 baseTex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * _Color;
                if (baseTex.a <= _Cutoff) discard;
                half3 shadeTex = SAMPLE_TEXTURE2D(_ShadeTex, sampler_ShadeTex, input.uv).rgb * _ShadeColor.rgb;
                half3 litCol = baseTex.rgb * _MiyukiFabricTint.rgb;
                half3 shadeCol = min(litCol, (baseTex.rgb * _ShadeColor.rgb * 0.65h + shadeTex * 0.35h) * _MiyukiFabricShadeTint.rgb);
                if (_MiyukiFabricWeaveStrength > 0.005h && _MiyukiFabricWeaveMode > 0.5h)
                {
                    float2 wUv = input.uv * max(4.0, _MiyukiFabricWeaveScale);
                    half weaveMod = 1.0h + (half)(sin((wUv.x + wUv.y) * 6.2831853) * 0.5) * saturate(_MiyukiFabricWeaveStrength) * 0.12h;
                    litCol *= weaveMod;
                    shadeCol *= weaveMod;
                }

                float3 N = normalize(input.normalWS) * IS_FRONT_VFACE(facing, 1.0h, -1.0h);
                float3 V = normalize(input.viewDirWS);
                Light mainLight = GetMainLight();
                float3 L = normalize(mainLight.direction);

                half toony = min(_ShadingToonyFactor, 0.995h);
                half shadeStep = smoothstep(-1.0h + toony, 1.0h - toony, dot(N, L) + _ShadingShiftFactor);
                half3 surfaceCol = lerp(shadeCol, litCol, shadeStep);

                half3 sh = SampleSH(N);
                half3 shEq = (SampleSH(float3(0, 1, 0)) + SampleSH(float3(0, -1, 0))) * 0.5h;
                half3 indirect = lerp(sh, shEq, _GiEqualization);
                half ndotv = saturate(dot(N, V));
                half fresnel = pow(saturate(1.0h - ndotv), _RimFresnelPower);

                // Soft HSR crystalline iridescent pearl-cyan-lavender rim shimmer + subtle specular lace glint
                half iridPhase = saturate(ndotv * 1.45h + abs(N.y) * 0.35h);
                half3 iridA = half3(0.58h, 0.92h, 1.00h);  // crystalline ice-cyan
                half3 iridB = half3(0.84h, 0.78h, 1.00h);  // soft iridescent pearl-lavender
                half3 iridC = half3(0.98h, 0.96h, 1.00h);  // luminous diamond-pearl
                half3 iridRim = lerp(lerp(iridA, iridB, saturate(iridPhase * 1.6h)), iridC, smoothstep(0.45h, 0.95h, iridPhase));
                half3 rimTint = lerp(_RimColor.rgb, iridRim, 0.62h);

                float3 H = SafeNormalize(L + V);
                half laceGlint = pow(saturate(dot(N, H)), 24.0h) * smoothstep(0.35h, 0.85h, baseTex.a) * 0.28h;

                half3 col = surfaceCol * (mainLight.color * 0.78h + indirect * 0.68h)
                    + rimTint * (fresnel * (0.44h + saturate(_MiyukiFabricSheen) * 0.22h))
                    + iridC * (laceGlint * mainLight.color);
                col = MixFog(col, input.fogCoord);
                return half4(col, saturate(baseTex.a));
            }
            ENDHLSL
        }
    }
    Fallback Off
}
