Shader "JoyfulPascal/SemiRealisticEyeCornea"
{
    Properties
    {
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        _MainTex ("Main Tex", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _Color ("Color", Color) = (1, 1, 1, 1)

        _CorneaIor ("Cornea IOR", Range(1.0, 2.0)) = 1.38
        _IrisDepth ("Iris Parallax Depth", Range(0.0, 0.15)) = 0.045
        _CorneaSmoothness ("Cornea Smoothness", Range(0.5, 0.995)) = 0.97
        _CatchlightBoost ("Catchlight Boost", Range(0.0, 3.0)) = 1.35
        _ScleraSssTint ("Sclera SSS Tint", Color) = (0.96, 0.85, 0.84, 1)
        _IblIntensity ("IBL Intensity", Range(0, 2.0)) = 1.15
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

            #include "./MiyukiPbrCommon.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Color;
                float _CorneaIor;
                float _IrisDepth;
                half _CorneaSmoothness;
                half _CatchlightBoost;
                half4 _ScleraSssTint;
                half _IblIntensity;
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
                float3 N = normalize(input.normalWS);
                float3 V = normalize(input.viewDirWS);
                float2 uv = input.uv;

                bool hasTangent = dot(input.tangentWS, input.tangentWS) > 1e-4 && dot(input.bitangentWS, input.bitangentWS) > 1e-4;
                float2 viewTS = float2(0.0, 0.0);
                if (hasTangent)
                {
                    float3 T = normalize(input.tangentWS);
                    float3 B = normalize(input.bitangentWS);
                    viewTS = float2(dot(V, T), dot(V, B));
                }

                bool isMiyukiIrisAtlas = (uv.x >= 0.52 && uv.y >= 0.72);
                half3 albedo;
                float corneaMask = 1.0;

                if (isMiyukiIrisAtlas)
                {
                    float2 irisCenter = float2(uv.x > 0.75 ? 0.874 : 0.626, 0.877);
                    float2 rel = uv - irisCenter;
                    float rad = length(rel) / 0.078;
                    float pupilMask = saturate(1.0 - rad);
                    float refrScale = (_IrisDepth * pupilMask) / max(1.0, _CorneaIor);
                    float2 refractedUv = clamp(uv - viewTS * refrScale, float2(0.525, 0.725), float2(0.995, 0.995));
                    albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, refractedUv).rgb * _BaseColor.rgb;
                    corneaMask = smoothstep(1.05, 0.45, rad);
                }
                else
                {
                    // Gentle tangent-space parallax fallback for generic VRM eye meshes while avoiding UV border bleed
                    float2 refractedUv = clamp(uv - viewTS * (_IrisDepth * 0.25 / max(1.0, _CorneaIor)), float2(0.002, 0.002), float2(0.998, 0.998));
                    albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, refractedUv).rgb * _BaseColor.rgb;
                    corneaMask = 0.65;
                }

                Light mainLight = GetMiyukiMainLight(input.positionWS);
                float3 L = normalize(mainLight.direction);
                half shadowAtten = lerp(0.35h, 1.0h, mainLight.shadowAttenuation) * mainLight.distanceAttenuation;

                float ndotl = dot(N, L);
                float wrapDiff = EvaluateWrapDiffuse(ndotl, 0.32);
                half3 scleraSss = isMiyukiIrisAtlas
                    ? half3(0.0h, 0.0h, 0.0h)
                    : EvaluateSkinSssTerminator(ndotl, _ScleraSssTint.rgb, 0.22h, shadowAtten);

                float iorRatio = (_CorneaIor - 1.0) / (_CorneaIor + 1.0);
                float f0Scalar = iorRatio * iorRatio;
                float3 corneaF0 = float3(f0Scalar, f0Scalar, f0Scalar);
                float corneaRoughness = clamp(1.0 - _CorneaSmoothness, 0.025, 0.45);

                half creaseScale, tearScale, blushScale;
                GetMiyukiMicroDetailScale(creaseScale, tearScale, blushScale);
                half tearWet = saturate((half)_MiyukiFaceMicroDetailWeights.w) * tearScale;
                half effectiveCatchlight = _CatchlightBoost * (1.0h + tearWet * 0.45h);

                float3 specDirect = EvaluateGGXSpecular(N, V, L, corneaF0, corneaRoughness) * (float)effectiveCatchlight * corneaMask;
                half3 direct = (albedo * (wrapDiff * shadowAtten + scleraSss) + (half3)specDirect * shadowAtten) * mainLight.color;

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
                            half addAtten = addLight.distanceAttenuation * lerp(0.55h, 1.0h, addLight.shadowAttenuation);
                            float addWrap = EvaluateWrapDiffuse(dot(N, addL), 0.32);
                            half3 addSpec = (half3)EvaluateGGXSpecular(N, V, addL, corneaF0, corneaRoughness) * (effectiveCatchlight * 0.65h * (half)corneaMask);
                            direct += (albedo * addWrap + addSpec) * addLight.color * addAtten;
                        }
                    LIGHT_LOOP_END
                #endif

                // Sharp Fresnel IBL cornea catchlight reflection (URP 17 Forward+ clustered probe)
                float3 R = reflect(-V, N);
                float ndotv = saturate(dot(N, V));
                float fresnel = MiyukiFresnelSchlick(corneaF0, ndotv).x;
                half3 envCatchlight = GlossyEnvironmentReflection((half3)R, input.positionWS, (half)corneaRoughness, 1.0h, screenUV);
                half3 shGI = EvaluateCalibratedPbrIrradiance(N) + EvaluateMiyukiPbrLumenBounce(input.positionWS, N, screenUV, 1.0h) * 0.65h;
                half3 ibl = (albedo * shGI * 0.80h + envCatchlight * (fresnel * effectiveCatchlight * (half)corneaMask)) * _IblIntensity;

                // Dynamic lower-cornea tear meniscus glint driven by ARKit-52 tearMeniscus
                half3 tearGlint = half3(0.0h, 0.0h, 0.0h);
                if (tearWet > 0.002h)
                {
                    float lowerArc = isMiyukiIrisAtlas
                        ? (smoothstep(0.030, 0.056, -(uv.y - 0.877)) * (1.0 - smoothstep(0.056, 0.074, -(uv.y - 0.877))))
                        : smoothstep(0.24, 0.05, uv.y);
                    tearGlint = half3(0.72h, 0.84h, 1.0h) * ((half)lowerArc * tearWet * 0.42h);
                }

                half tonemapComp = _MiyukiPbrTonemapComp > 0.01 ? (half)_MiyukiPbrTonemapComp : 1.0h;
                half3 col = (direct + ibl + tearGlint) * tonemapComp;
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Color;
                float _CorneaIor;
                float _IrisDepth;
                half _CorneaSmoothness;
                half _CatchlightBoost;
                half4 _ScleraSssTint;
                half _IblIntensity;
            CBUFFER_END

            float3 _LightDirection;
            float3 _LightPosition;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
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
                return o;
            }
            half4 ShadowPassFragment(Varyings input) : SV_Target { return 0; }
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

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Color;
                float _CorneaIor;
                float _IrisDepth;
                half _CorneaSmoothness;
                half _CatchlightBoost;
                half4 _ScleraSssTint;
                half _IblIntensity;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings DepthOnlyVertex(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return o;
            }
            half4 DepthOnlyFragment(Varyings input) : SV_Target { return 0; }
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half4 _Color;
                float _CorneaIor;
                float _IrisDepth;
                half _CorneaSmoothness;
                half _CatchlightBoost;
                half4 _ScleraSssTint;
                half _IblIntensity;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings DepthNormalsVertex(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }
            half4 DepthNormalsFragment(Varyings input) : SV_Target { return half4(NormalizeNormalPerPixel(input.normalWS), 0.0); }
            ENDHLSL
        }
    }
    Fallback Off
}
