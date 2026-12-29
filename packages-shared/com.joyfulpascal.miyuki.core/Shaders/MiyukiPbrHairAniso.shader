Shader "JoyfulPascal/SemiRealisticHairAniso"
{
    Properties
    {
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        _MainTex ("Main Tex", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _Color ("Color", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Strand Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0, 2.0)) = 0.65

        _PrimaryShift ("Primary Shift", Range(-1, 1)) = -0.06
        _SecondaryShift ("Secondary Shift", Range(-1, 1)) = 0.14
        _PrimarySpecExp ("Primary Specular Exponent", Range(4, 256)) = 110.0
        _SecondarySpecExp ("Secondary Specular Exponent", Range(4, 256)) = 48.0
        _PrimarySpecColor ("Primary Specular Color", Color) = (0.78, 0.86, 1.0, 1)
        _SecondarySpecColor ("Secondary Specular Color", Color) = (0.45, 0.60, 0.92, 1)
        _TransmissionStrength ("Transmission Strength", Range(0, 1)) = 0.22
        _IblIntensity ("IBL Intensity", Range(0, 2.0)) = 0.72
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.40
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
            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _LIGHT_LAYERS
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer
            #pragma shader_feature_local _ALPHATEST_ON

            #include "./MiyukiPbrCommon.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Color;
                half _BumpScale;
                half _PrimaryShift;
                half _SecondaryShift;
                half _PrimarySpecExp;
                half _SecondarySpecExp;
                half4 _PrimarySpecColor;
                half4 _SecondarySpecColor;
                half _TransmissionStrength;
                half _IblIntensity;
                half _Cutoff;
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

            inline float KajiyaKayStrandSpecular(float3 T, float3 V, float3 L, float exponent)
            {
                float3 H = SafeNormalize(L + V);
                float dotTH = dot(T, H);
                float sinTH = sqrt(max(0.0, 1.0 - dotTH * dotTH));
                float dirAtten = smoothstep(-1.0, 0.0, dotTH);
                return dirAtten * pow(sinTH, max(4.0, exponent));
            }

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
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                o.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                return o;
            }

            half4 frag(Varyings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                #if defined(_ALPHATEST_ON)
                    clip(baseTex.a - _Cutoff);
                #endif

                bool isBackface = IS_FRONT_VFACE(facing, false, true);
                float3 N_geo = normalize(input.normalWS) * (isBackface ? -1.0 : 1.0);
                half3 nTS = isBackface
                    ? half3(0.0h, 0.0h, 1.0h)
                    : UnpackNormalScaleSafe(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                float3 N = TransformTangentNormalToWorld(nTS, N_geo, input.tangentWS, input.bitangentWS);
                float3 V = normalize(input.viewDirWS);

                float bLenSq = dot(input.bitangentWS, input.bitangentWS);
                float3 strandBitangent = bLenSq > 1e-4
                    ? normalize(lerp(normalize(input.bitangentWS), float3(0.0, -1.0, 0.0), 0.25))
                    : float3(0.0, -1.0, 0.0);
                float strandPerturb = (nTS.x * 0.20 + nTS.y * 0.08);
                float3 T1 = normalize(strandBitangent + N * (_PrimaryShift + strandPerturb));
                float3 T2 = normalize(strandBitangent + N * (_SecondaryShift + strandPerturb * 0.65));

                Light mainLight = GetMiyukiMainLight(input.positionWS);
                float3 L = normalize(mainLight.direction);
                half shadowAtten = lerp(0.28h, 1.0h, mainLight.shadowAttenuation) * mainLight.distanceAttenuation;

                float wrapDiff = EvaluateWrapDiffuse(dot(N, L), 0.36);
                half3 diffuse = baseTex.rgb * wrapDiff * shadowAtten * mainLight.color;

                // Dual-lobe Kajiya-Kay anisotropic strand specular
                half3 hairSpec = half3(0.0h, 0.0h, 0.0h);
                if (!isBackface)
                {
                    float ndotlMask = smoothstep(-0.12, 0.45, dot(N_geo, L));
                    float spec1 = KajiyaKayStrandSpecular(T1, V, L, _PrimarySpecExp) * 0.44;
                    float spec2 = KajiyaKayStrandSpecular(T2, V, L, _SecondarySpecExp) * 0.28;
                    hairSpec += (_PrimarySpecColor.rgb * (half)spec1 + _SecondarySpecColor.rgb * (half)spec2 * baseTex.rgb * 1.8h)
                        * mainLight.color * (ndotlMask * shadowAtten);
                }
                else
                {
                    diffuse *= 0.52h;
                }

                // Back-lit translucent hair transmission
                float transFactor = pow(saturate(dot(V, -L)), 3.0) * (0.35 + 0.65 * (1.0 - saturate(dot(N, L))));
                half3 transmission = baseTex.rgb * mainLight.color * (transFactor * _TransmissionStrength);

                half3 direct = diffuse + hairSpec + transmission;

                float2 screenUV = GetNormalizedScreenSpaceUV(input.pos);
                #if defined(_ADDITIONAL_LIGHTS)
                    uint lightCount = GetAdditionalLightsCount();
                    uint meshRenderingLayers = GetMeshRenderingLayer();
                    InputData inputData = (InputData)0;
                    inputData.positionWS = input.positionWS;
                    inputData.normalWS = N;
                    inputData.viewDirectionWS = V;
                    inputData.normalizedScreenSpaceUV = screenUV;
                    LIGHT_LOOP_BEGIN(lightCount)
                        Light addLight = GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1));
                        #ifdef _LIGHT_LAYERS
                        if (IsMatchingLightLayer(addLight.layerMask, meshRenderingLayers))
                        #endif
                        {
                            float3 addL = normalize(addLight.direction);
                            half addAtten = addLight.distanceAttenuation * lerp(0.50h, 1.0h, addLight.shadowAttenuation);
                            float addWrap = EvaluateWrapDiffuse(dot(N, addL), 0.34);
                            float addNdotLMask = smoothstep(-0.12, 0.45, dot(N_geo, addL));
                            half addSpec1 = isBackface ? 0.0h : (half)(KajiyaKayStrandSpecular(T1, V, addL, _PrimarySpecExp) * 0.28 * addNdotLMask);
                            direct += (baseTex.rgb * addWrap + _PrimarySpecColor.rgb * addSpec1) * addLight.color * addAtten;
                        }
                    LIGHT_LOOP_END
                #endif

                // Hair-specific IBL: calibrated irradiance + Forward+ clustered probe sheen
                half ao = SampleMiyukiSsao(screenUV, 0.35h);
                half3 shIbl = (EvaluateCalibratedPbrIrradiance(N) + EvaluateMiyukiPbrLumenBounce(input.positionWS, N, screenUV, 1.0h)) * baseTex.rgb * (0.78h * _IblIntensity * ao);
                float3 R = reflect(-V, N);
                half3 envSpec = GlossyEnvironmentReflection((half3)R, input.positionWS, 0.60h, ao, screenUV);
                half3 hairSheenIbl = envSpec * lerp(baseTex.rgb, half3(0.76h, 0.84h, 1.0h), 0.24h) * (0.15h * _IblIntensity);
                half3 ibl = max(shIbl + hairSheenIbl, baseTex.rgb * (_IblIntensity * 0.18h * ao));
                half tonemapComp = _MiyukiPbrTonemapComp > 0.01 ? (half)_MiyukiPbrTonemapComp : 1.0h;
                half3 col = (direct + ibl) * tonemapComp;
                col = MixFog(col, input.fogCoord);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma shader_feature_local _ALPHATEST_ON
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Color;
                half _BumpScale;
                half _PrimaryShift;
                half _SecondaryShift;
                half _PrimarySpecExp;
                half _SecondarySpecExp;
                half4 _PrimarySpecColor;
                half4 _SecondarySpecColor;
                half _TransmissionStrength;
                half _IblIntensity;
                half _Cutoff;
            CBUFFER_END

            float3 _LightDirection;
            float3 _LightPosition;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings ShadowPassVertex(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(input.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirWS = normalize(_LightPosition - posWS);
                #else
                    float3 lightDirWS = _LightDirection;
                #endif
                o.positionCS = TransformWorldToHClip(ApplyShadowBias(posWS, normWS, lightDirWS));
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return o;
            }
            half4 ShadowPassFragment(Varyings input) : SV_Target
            {
                #if defined(_ALPHATEST_ON)
                    half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(a - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ALPHATEST_ON
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Color;
                half _BumpScale;
                half _PrimaryShift;
                half _SecondaryShift;
                half _PrimarySpecExp;
                half _SecondarySpecExp;
                half4 _PrimarySpecColor;
                half4 _SecondarySpecColor;
                half _TransmissionStrength;
                half _IblIntensity;
                half _Cutoff;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings DepthOnlyVertex(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return o;
            }
            half4 DepthOnlyFragment(Varyings input) : SV_Target
            {
                #if defined(_ALPHATEST_ON)
                    half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(a - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ALPHATEST_ON
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Color;
                half _BumpScale;
                half _PrimaryShift;
                half _SecondaryShift;
                half _PrimarySpecExp;
                half _SecondarySpecExp;
                half4 _PrimarySpecColor;
                half4 _SecondarySpecColor;
                half _TransmissionStrength;
                half _IblIntensity;
                half _Cutoff;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float2 uv : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings DepthNormalsVertex(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return o;
            }
            half4 DepthNormalsFragment(Varyings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                #if defined(_ALPHATEST_ON)
                    half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(a - _Cutoff);
                #endif
                return half4(NormalizeNormalPerPixel(input.normalWS * IS_FRONT_VFACE(facing, 1.0h, -1.0h)), 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
