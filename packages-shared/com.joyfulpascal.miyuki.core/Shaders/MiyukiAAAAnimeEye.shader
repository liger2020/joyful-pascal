Shader "JoyfulPascal/AAAAnimeEye"
{
    Properties
    {
        _Color ("Base Color", Color) = (1, 1, 1, 1)
        _MainTex ("Base Map", 2D) = "white" {}
        _ShadeColor ("Sclera/Iris AO Tint", Color) = (0.78, 0.80, 0.94, 1)
        _ParallaxDepth ("Cornea Parallax Depth", Range(0, 0.04)) = 0.022
        _UpperLidAoStrength ("Upper-Lid AO Shelf", Range(0, 1)) = 0.44
        _MeniscusStrength ("Lower-Lid Tear Meniscus", Range(0, 1)) = 0.50
        _JewelRingIntensity ("HSR/BA Jewel Prism Intensity", Range(0, 1.5)) = 0.56
        _IrisRimGlowColor ("Sapphire Prism Rim Color", Color) = (0.34, 0.58, 1.0, 1)
        _CaruncleTint ("Medial Caruncle Pink", Color) = (0.98, 0.66, 0.70, 1)
        _GiEqualization ("GI Equalization", Range(0, 1)) = 0.80
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
        }

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "./MiyukiCharacterCommon.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _ShadeColor;
                float _ParallaxDepth;
                half _UpperLidAoStrength;
                half _MeniscusStrength;
                half _JewelRingIntensity;
                half4 _IrisRimGlowColor;
                half4 _CaruncleTint;
                half _GiEqualization;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 tangentWS : TEXCOORD3;
                float3 bitangentWS : TEXCOORD4;
                float3 viewDirWS : TEXCOORD5;
                float fogCoord : TEXCOORD6;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                o.pos = posInputs.positionCS;
                o.positionWS = posInputs.positionWS;
                o.normalWS = normInputs.normalWS;
                o.tangentWS = normInputs.tangentWS;
                o.bitangentWS = normInputs.bitangentWS;
                o.viewDirWS = GetWorldSpaceViewDir(posInputs.positionWS);
                o.uv = TRANSFORM_TEX(input.uv, _MainTex);
                o.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 N = normalize(input.normalWS);
                float3 V = normalize(input.viewDirWS);
                float2 uv = input.uv;

                bool isIris = (uv.x >= 0.52 && uv.y >= 0.72);
                half3 texCol;
                half creaseScale, tearScale, blushScale;
                GetMiyukiMicroDetailScale(creaseScale, tearScale, blushScale);
                half effectiveMeniscus = saturate(_MeniscusStrength * (1.0h + saturate((half)_MiyukiFaceMicroDetailWeights.w) * tearScale * 1.35h));

                if (isIris)
                {
                    // Iris center in Unity UV (L ~ 0.874, R ~ 0.626, v ~ 0.877)
                    float2 irisCenter = float2(uv.x > 0.75 ? 0.874 : 0.626, 0.877);
                    float2 rel = uv - irisCenter;
                    float rad = length(rel) / 0.078;
                    float pupilMask = saturate(1.0 - rad);

                    // Cornea parallax UV refraction in tangent space + 2nd-order micro-jiggle + emotional dilation
                    float3 T = SafeNormalize(input.tangentWS);
                    float3 B = SafeNormalize(input.bitangentWS);
                    float2 viewTS = float2(dot(V, T), dot(V, B));
                    float dilationScale = 1.0 - clamp(_EyeDilation, -0.15, 0.25) * 0.14;
                    float2 refractedUv = irisCenter + rel * dilationScale - viewTS * (_ParallaxDepth * pupilMask) + _EyeMicroJiggle * 0.0025;
                    texCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, refractedUv).rgb * _Color.rgb;

                    // Multi-layer HSR / Blue Archive jewel-grade lower crescent + crystalline radial fiber sparkle
                    float angle = (dot(rel, rel) > 1e-8) ? atan2(rel.y, rel.x) : 0.0;
                    float facetWave = 0.55 + 0.45 * cos(angle * 16.0 + viewTS.x * 2.5);
                    float lowerCrescent = smoothstep(0.015, -0.048, rel.y) * smoothstep(0.95, 0.22, rad);
                    float ringGlow = smoothstep(0.32, 0.68, rad) * (1.0 - smoothstep(0.76, 0.96, rad));
                    half pulseBoost = 1.0h + max(0.0h, _EyeSparklePulse) * 0.55h;
                    texCol += _IrisRimGlowColor.rgb * (lowerCrescent * (0.28h + 0.22h * facetWave) * _JewelRingIntensity * pulseBoost);
                    texCol += half3(0.45h, 0.68h, 1.0h) * (ringGlow * lowerCrescent * facetWave * 0.24h * _JewelRingIntensity);

                    // Subtle deep sapphire limbal outline ring around outer iris perimeter
                    float limbal = smoothstep(0.84, 0.98, rad);
                    texCol = lerp(texCol, texCol * half3(0.55h, 0.58h, 0.78h), limbal * 0.45h);

                    // Upper-lid shadow shelf on top of iris
                    float upperShelf = smoothstep(0.014, 0.066, rel.y);
                    texCol = lerp(texCol, texCol * _ShadeColor.rgb * 0.72h, upperShelf * _UpperLidAoStrength);

                    // Crisp wet lower-lid tear meniscus glint
                    float lowerMeniscus = smoothstep(0.032, 0.056, -rel.y) * (1.0 - smoothstep(0.056, 0.072, -rel.y));
                    texCol += half3(0.52h, 0.64h, 0.85h) * (lowerMeniscus * effectiveMeniscus * 0.36h);
                }
                else
                {
                    // Sclera region: uv.x in [0..0.5], uv.y in [0.27..0.46]
                    texCol = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv).rgb * _Color.rgb;
                    float scleraV = saturate((uv.y - 0.27) / 0.19);
                    float upperAo = smoothstep(0.60, 0.96, scleraV);
                    texCol = lerp(texCol, texCol * _ShadeColor.rgb * 0.84h, upperAo * _UpperLidAoStrength);

                    // Pink medial caruncle shading at inner corners
                    float innerDist = min(abs(uv.x - 0.238), abs(uv.x - 0.262));
                    float caruncleMask = smoothstep(0.040, 0.006, innerDist) * smoothstep(0.75, 0.20, scleraV);
                    texCol = lerp(texCol, _CaruncleTint.rgb, caruncleMask * 0.42h);

                    // Wet lower-lid meniscus shimmer
                    float lowerRim = smoothstep(0.22, 0.04, scleraV);
                    texCol += half3(0.28h, 0.34h, 0.44h) * (lowerRim * effectiveMeniscus * 0.28h);
                }

                Light mainLight = GetMainLight();
                half3 sh = SampleSH(N);
                half3 shEq = (SampleSH(float3(0, 1, 0)) + SampleSH(float3(0, -1, 0))) * 0.5h;
                half3 indirect = lerp(sh, shEq, _GiEqualization);
                half3 col = texCol * lerp(half3(1, 1, 1), mainLight.color * 0.65h + indirect * 0.65h, 0.52h);
                col = MixFog(col, input.fogCoord);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back
            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings DepthOnlyVertex(Attributes input) { Varyings o; UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.positionCS = TransformObjectToHClip(input.positionOS.xyz); return o; }
            half4 DepthOnlyFragment(Varyings input) : SV_Target { return 0; }
            ENDHLSL
        }
    }
    Fallback Off
}
