Shader "JoyfulPascal/SemiRealisticSkinSSS"
{
    Properties
    {
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        _MainTex ("Main Tex", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _Color ("Color", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0, 2.0)) = 0.65
        _MetallicGlossMap ("Metallic Gloss Map", 2D) = "black" {}
        _OcclusionMap ("Occlusion Map", 2D) = "white" {}

        _Smoothness ("Smoothness", Range(0.02, 0.98)) = 0.34
        _SssColor ("SSS Terminator Color", Color) = (1.00, 0.56, 0.48, 1)
        _SssStrength ("SSS Strength", Range(0, 1)) = 0.44
        _WrapFactor ("Wrap Factor", Range(0, 0.8)) = 0.30
        _SpecLobe2Smoothness ("Secondary Specular Smoothness", Range(0.05, 0.98)) = 0.66
        _IblIntensity ("IBL Intensity", Range(0, 2.0)) = 0.88
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        _FaceUvScaleOffset ("Face UV Scale Offset (0=Body)", Vector) = (0, 0, 0, 0)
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
            #pragma shader_feature_local _OCCLUSIONMAP
            #pragma shader_feature_local _METALLICGLOSSMAP

            #include "./MiyukiPbrCommon.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap);
            SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_OcclusionMap);
            SAMPLER(sampler_OcclusionMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Color;
                half _BumpScale;
                half _Smoothness;
                half4 _SssColor;
                half _SssStrength;
                half _WrapFactor;
                half _SpecLobe2Smoothness;
                half _IblIntensity;
                half _Cutoff;
                float4 _FaceUvScaleOffset;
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
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                o.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                return o;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 baseTex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                #if defined(_ALPHATEST_ON)
                    clip(baseTex.a - _Cutoff);
                #endif

                half3 nTS = UnpackNormalScaleSafe(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);

                #if defined(_METALLICGLOSSMAP)
                    half4 mgSample = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, input.uv);
                    float smoothness = saturate(_Smoothness * (0.85 + 0.15 * mgSample.a));
                #else
                    float smoothness = saturate(_Smoothness);
                #endif

                // ARKit-52 dynamic face micro-creases, capillary cheek blush, and lower-lid tear sheen (face-only)
                half3 activeSssColor = _SssColor.rgb;
                if (abs(_FaceUvScaleOffset.x) > 0.01 && abs(_FaceUvScaleOffset.y) > 0.01)
                {
                    half creaseScale, tearScale, blushScale;
                    GetMiyukiMicroDetailScale(creaseScale, tearScale, blushScale);
                    half microFurrow = saturate((half)_MiyukiFaceMicroDetailWeights.x) * creaseScale;
                    half microDimple = saturate((half)_MiyukiFaceMicroDetailWeights.y) * creaseScale;
                    half microBlush = saturate((half)_MiyukiFaceMicroDetailWeights.z) * blushScale;
                    half microTear = saturate((half)_MiyukiFaceMicroDetailWeights.w) * tearScale;

                    if ((microFurrow + microDimple + microBlush + microTear) > 0.002h)
                    {
                        float2 faceUv = saturate(input.uv * _FaceUvScaleOffset.xy + _FaceUvScaleOffset.zw);
                        if (microFurrow > 0.002h)
                        {
                            float2 gL = (faceUv - float2(0.474, 0.545)) / float2(0.011, 0.028);
                            float2 gR = (faceUv - float2(0.526, 0.545)) / float2(0.011, 0.028);
                            float wL = exp(-0.5 * dot(gL, gL));
                            float wR = exp(-0.5 * dot(gR, gR));
                            nTS.x += (half)((-gL.x * wL - gR.x * wR) * 0.24 * (float)microFurrow);
                            nTS.y += (half)((-gL.y * wL - gR.y * wR) * 0.08 * (float)microFurrow);
                        }
                        if (microDimple > 0.002h)
                        {
                            float2 dL = (faceUv - float2(0.382, 0.312)) / float2(0.026, 0.032);
                            float2 dR = (faceUv - float2(0.618, 0.312)) / float2(0.026, 0.032);
                            float wDL = exp(-0.5 * dot(dL, dL));
                            float wDR = exp(-0.5 * dot(dR, dR));
                            nTS.x += (half)((dL.x * wDL + dR.x * wDR) * 0.20 * (float)microDimple);
                            nTS.y += (half)((dL.y * wDL + dR.y * wDR) * 0.14 * (float)microDimple);
                        }
                        nTS = SafeNormalize(nTS);

                        if (microBlush > 0.002h)
                        {
                            float ax = abs(faceUv.x - 0.5) * 2.0;
                            float2 ch = float2((ax - 0.44) / 0.22, (faceUv.y - 0.42) / 0.11);
                            half blushMask = (half)exp(-0.5 * dot(ch, ch));
                            baseTex.rgb = lerp(baseTex.rgb, baseTex.rgb * half3(1.0h, 0.80h, 0.80h), blushMask * microBlush * 0.48h);
                            activeSssColor = lerp(activeSssColor, half3(1.0h, 0.48h, 0.46h), blushMask * microBlush * 0.42h);
                        }
                        if (microTear > 0.002h)
                        {
                            float2 tL = (faceUv - float2(0.360, 0.442)) / float2(0.048, 0.010);
                            float2 tR = (faceUv - float2(0.640, 0.442)) / float2(0.048, 0.010);
                            float tearMask = saturate(exp(-0.5 * dot(tL, tL)) + exp(-0.5 * dot(tR, tR)));
                            smoothness = saturate(smoothness + tearMask * (float)microTear * 0.45);
                        }
                    }
                }

                float3 N = TransformTangentNormalToWorld(nTS, input.normalWS, input.tangentWS, input.bitangentWS);
                float3 V = normalize(input.viewDirWS);
                #if defined(_OCCLUSIONMAP)
                    half occ = SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, input.uv).g;
                #else
                    half occ = 1.0h;
                #endif
                float2 screenUV = GetNormalizedScreenSpaceUV(input.pos);
                occ *= SampleMiyukiSsao(screenUV, 0.25h);
                float roughness1 = clamp(1.0 - smoothness, 0.06, 0.96);
                float roughness2 = clamp(1.0 - _SpecLobe2Smoothness, 0.05, 0.92);

                Light mainLight = GetMiyukiMainLight(input.positionWS);
                float3 L = normalize(mainLight.direction);
                // When main directional key is backlit (window stages), softly blend toward front character key
                float backlitFactor = saturate((0.20 - dot(L, V)) * 1.4);
                float3 frontKeyDir = _MiyukiCharKeyDir.w > 0.5
                    ? normalize(_MiyukiCharKeyDir.xyz)
                    : normalize(V + float3(0.18, 0.35, 0.25));
                float3 effectiveL = SafeNormalize(lerp(L, frontKeyDir, backlitFactor * 0.58));

                float rawNdotL = dot(N, effectiveL);
                half shadowAtten = lerp(0.54h, 1.0h, mainLight.shadowAttenuation) * mainLight.distanceAttenuation;

                half3 skinDiffuseFactor = EvaluatePreIntegratedSkinDiffuse(rawNdotL, activeSssColor, _SssStrength, shadowAtten);
                half3 effectiveMainColor = max(mainLight.color, half3(0.42h, 0.41h, 0.44h));
                half3 diffuse = baseTex.rgb * skinDiffuseFactor * effectiveMainColor;

                float3 skinF0 = float3(0.028, 0.028, 0.028);
                float3 spec1 = EvaluateGGXSpecular(N, V, effectiveL, skinF0, roughness1) * 0.65;
                float3 spec2 = EvaluateGGXSpecular(N, V, effectiveL, skinF0, roughness2) * 0.32;
                half3 specular = (half3)(spec1 + spec2) * effectiveMainColor * shadowAtten;

                half3 direct = diffuse + specular;

                #if defined(_ADDITIONAL_LIGHTS)
                    uint lightCount = GetAdditionalLightsCount();
                    uint meshRenderingLayers = GetMeshRenderingLayer();
                    InputData inputData = (InputData)0;
                    inputData.positionWS = input.positionWS;
                    inputData.normalWS = N;
                    inputData.viewDirectionWS = V;
                    inputData.normalizedScreenSpaceUV = screenUV;
                    half3 addAccum = half3(0.0h, 0.0h, 0.0h);
                    LIGHT_LOOP_BEGIN(lightCount)
                        Light addLight = GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1));
                        #ifdef _LIGHT_LAYERS
                        if (IsMatchingLightLayer(addLight.layerMask, meshRenderingLayers))
                        #endif
                        {
                            float3 addL = normalize(addLight.direction);
                            float addRawNdotL = dot(N, addL);
                            half addAtten = addLight.distanceAttenuation * lerp(0.55h, 1.0h, addLight.shadowAttenuation);
                            half3 addSkinDiff = EvaluatePreIntegratedSkinDiffuse(addRawNdotL, _SssColor.rgb, _SssStrength * 0.42h, addAtten);
                            half3 addSpec = (half3)EvaluateGGXSpecular(N, V, addL, skinF0, roughness1) * 0.30h;
                            addAccum += (baseTex.rgb * addSkinDiff + addSpec * addAtten) * addLight.color;
                        }
                    LIGHT_LOOP_END
                    // Soft-compress multi-light stage accumulation so 6+ concert spots accent skin without clipping white
                    direct += addAccum / (1.0h + addAccum * 0.65h);
                #endif

                half3 ibl = EvaluatePbrIbl(N, V, input.positionWS, screenUV, baseTex.rgb, 0.0h, roughness1, occ, _IblIntensity);
                ibl = max(ibl, baseTex.rgb * (_IblIntensity * 0.20h * occ));

                // Subtle grazing velvet peach rim so PBR silhouettes read cleanly against dark stages
                float rim = pow(1.0 - saturate(dot(N, V)), 3.2);
                half3 velvetRim = baseTex.rgb * half3(1.04h, 0.96h, 0.94h) * (half)(rim * 0.09) * GetMiyukiLookDevRimScale();

                half tonemapComp = _MiyukiPbrTonemapComp > 0.01 ? (half)_MiyukiPbrTonemapComp : 1.0h;
                half3 col = (direct + ibl + velvetRim) * tonemapComp;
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
            Cull Back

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
                half _Smoothness;
                half4 _SssColor;
                half _SssStrength;
                half _WrapFactor;
                half _SpecLobe2Smoothness;
                half _IblIntensity;
                half _Cutoff;
                float4 _FaceUvScaleOffset;
            CBUFFER_END

            float3 _LightDirection;
            float3 _LightPosition;
            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };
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
            Cull Back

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
                half _Smoothness;
                half4 _SssColor;
                half _SssStrength;
                half _WrapFactor;
                half _SpecLobe2Smoothness;
                half _IblIntensity;
                half _Cutoff;
                float4 _FaceUvScaleOffset;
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
            Cull Back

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
                half _Smoothness;
                half4 _SssColor;
                half _SssStrength;
                half _WrapFactor;
                half _SpecLobe2Smoothness;
                half _IblIntensity;
                half _Cutoff;
                float4 _FaceUvScaleOffset;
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
            half4 DepthNormalsFragment(Varyings input) : SV_Target
            {
                #if defined(_ALPHATEST_ON)
                    half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(a - _Cutoff);
                #endif
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
