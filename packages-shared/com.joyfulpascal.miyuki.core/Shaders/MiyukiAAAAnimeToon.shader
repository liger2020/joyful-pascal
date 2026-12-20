Shader "JoyfulPascal/AAAAnimeToon"
{
    Properties
    {
        _Color ("Base Color", Color) = (1, 1, 1, 1)
        _MainTex ("Base Map", 2D) = "white" {}
        _ShadeColor ("Shade Color", Color) = (0.72, 0.80, 0.88, 1)
        _ShadeTex ("Shade Map", 2D) = "white" {}
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Float) = 1.0

        _SpecMaskMap ("ZZZ Spec/Metal/AO Mask (R=Metal, G=Gloss, B=AO)", 2D) = "white" {}
        _SpecMaskStrength ("ZZZ SpecMask Influence", Range(0, 1)) = 0.0

        _ShadingShiftFactor ("Shading Shift", Range(-1, 1)) = -0.05
        _ShadingToonyFactor ("Shading Toony", Range(0, 1)) = 0.88
        _GiEqualization ("GI Equalization", Range(0, 1)) = 0.42

        _ClearCoatStrength ("Pearl ClearCoat Specular (Nails/Gloss)", Range(0, 1)) = 0.0
        _MetallicSpecStrength ("Metallic/Crystal Specular", Range(0, 1.5)) = 0.0
        _SpecColor ("Specular Tint", Color) = (1, 0.96, 0.98, 1)

        _RimColor ("Rim Color", Color) = (0.18, 0.36, 0.36, 1)
        _RimFresnelPower ("Rim Fresnel Power", Range(1, 16)) = 4.6
        _RimLift ("Rim Lift", Range(0, 1)) = 0.02
        _BackRimBoost ("ZZZ Back Rim Boost", Range(0.5, 2.0)) = 1.15

        _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 2

        _OutlineWidth ("Outline Width", Range(0, 0.02)) = 0.00090
        _OutlineColor ("Outline Color", Color) = (0.08, 0.20, 0.22, 1)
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
            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _LIGHT_LAYERS
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer
            #include "./MiyukiCharacterCommon.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_ShadeTex);
            SAMPLER(sampler_ShadeTex);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_SpecMaskMap);
            SAMPLER(sampler_SpecMaskMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _ShadeColor;
                half _BumpScale;
                half _SpecMaskStrength;
                half _ShadingShiftFactor;
                half _ShadingToonyFactor;
                half _GiEqualization;
                half _ClearCoatStrength;
                half _MetallicSpecStrength;
                half4 _SpecColor;
                half4 _RimColor;
                half _RimFresnelPower;
                half _RimLift;
                half _BackRimBoost;
                half4 _EmissionColor;
                float _Cull;
                float _OutlineWidth;
                half4 _OutlineColor;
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
                Varyings o; UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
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

            half4 frag(Varyings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 baseTex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * _Color;
                half3 shadeTex = SAMPLE_TEXTURE2D(_ShadeTex, sampler_ShadeTex, input.uv).rgb * _ShadeColor.rgb;
                half3 litCol = baseTex.rgb;
                half3 shadeCol = min(litCol, litCol * _ShadeColor.rgb * 0.55h + shadeTex * 0.45h);

                float3 N_geo = normalize(input.normalWS) * IS_FRONT_VFACE(facing, 1.0h, -1.0h);
                float3 N = N_geo;
                if (_BumpScale > 0.02h)
                {
                    float tLenSq = dot(input.tangentWS, input.tangentWS);
                    float bLenSq = dot(input.bitangentWS, input.bitangentWS);
                    if (tLenSq > 0.0001 && bLenSq > 0.0001)
                    {
                        half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                        float3 T_ws = SafeNormalize(input.tangentWS - N_geo * dot(N_geo, input.tangentWS));
                        float3 B_ws = SafeNormalize(input.bitangentWS - N_geo * dot(N_geo, input.bitangentWS));
                        N = SafeNormalize(T_ws * nTS.x + B_ws * nTS.y + N_geo * nTS.z);
                    }
                }
                float3 V = normalize(input.viewDirWS);
                Light mainLight = GetMainLight();
                float3 L_raw = normalize(mainLight.direction);
                float3 L = GetCharacterKeyDirection(L_raw);

                // Backward-compatible ZZZ SpecMask (R=Metal, G=Gloss, B=Crease AO)
                half maskInfluence = saturate(_SpecMaskStrength);
                half3 specMask = half3(1.0h, 0.5h, 1.0h);
                if (maskInfluence > 0.005h)
                {
                    specMask = SAMPLE_TEXTURE2D(_SpecMaskMap, sampler_SpecMaskMap, input.uv).rgb;
                }
                half creaseAo = lerp(1.0h, saturate(specMask.b), maskInfluence * 0.60h);

                half toony = min(_ShadingToonyFactor, 0.995h);
                half shadeStep = smoothstep(-1.0h + toony, 1.0h - toony, dot(N, L) + _ShadingShiftFactor - (1.0h - creaseAo) * 0.18h);
                half3 surfaceCol = lerp(shadeCol, litCol, shadeStep) * lerp(1.0h, creaseAo, 0.45h);

                // Optional pearl-pink clearcoat (3D fingernails) or ZZZ crisp metallic/enamel/crystal specular
                half effMetal = lerp(_MetallicSpecStrength, max(_MetallicSpecStrength, specMask.r * 1.15h), maskInfluence);
                half effCoat = lerp(_ClearCoatStrength, max(_ClearCoatStrength, specMask.g * 0.72h), maskInfluence);
                if (effCoat > 0.01h || effMetal > 0.01h)
                {
                    float3 H = SafeNormalize(L + V);
                    half ndoth = saturate(dot(N, H));
                    half glossExp = lerp(18.0h, 42.0h, lerp(0.35h, specMask.g, maskInfluence));
                    half coat = smoothstep(0.88h, 0.96h, ndoth) * effCoat * 0.65h;
                    // ZZZ-style crisp cel-stepped metallic highlight + tight Blinn-Phong sheen + grazing reflection
                    half metalBand = smoothstep(0.84h, 0.93h, ndoth) * 0.55h + pow(ndoth, glossExp) * 0.55h;
                    half metalFres = pow(saturate(1.0h - saturate(dot(N, V))), 3.5h) * 0.28h;
                    half3 metalTint = lerp(_SpecColor.rgb, max(_SpecColor.rgb, litCol * 1.25h), maskInfluence * specMask.r * 0.65h);
                    surfaceCol += _SpecColor.rgb * (coat * mainLight.color);
                    surfaceCol += metalTint * ((metalBand + metalFres) * effMetal) * mainLight.color;
                }

                half3 sh = SampleSH(N);
                half3 shEq = (SampleSH(float3(0, 1, 0)) + SampleSH(float3(0, -1, 0))) * 0.5h;
                half3 indirect = lerp(sh, shEq, _GiEqualization);
                half3 directLight = lerp(mainLight.color, max(mainLight.color, half3(0.76h, 0.78h, 0.86h)), _MiyukiCharKeyDir.w * 0.55h);
                half3 roomBounce = _MiyukiFillColor.rgb * 0.40h;

                #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                uint meshRenderingLayers = GetMeshRenderingLayer();
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = V;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.pos);
                LIGHT_LOOP_BEGIN(lightCount)
                    Light addLight = GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1));
                    #ifdef _LIGHT_LAYERS
                    if (IsMatchingLightLayer(addLight.layerMask, meshRenderingLayers))
                    #endif
                    {
                        half addWeight = saturate(dot(N, addLight.direction) * 0.40h + 0.60h) * addLight.distanceAttenuation;
                        roomBounce += addLight.color * (addWeight * 0.24h);
                    }
                LIGHT_LOOP_END
                #endif

                half3 col = surfaceCol * (directLight * 0.78h + indirect * 0.64h + min(roomBounce, half3(0.45h, 0.40h, 0.36h)));

                col += _EmissionColor.rgb;
                col += EvaluateDepthRejectedSilhouetteRim(input.pos, N, V, L_raw, _RimColor.rgb, _RimFresnelPower, _RimLift, 1.9h) * _BackRimBoost;
                if (_MiyukiWardrobeShimmerPulse > 0.005h)
                {
                    half shimmerFres = pow(saturate(1.0h - saturate(dot(N, V))), 2.6h);
                    col += half3(0.55h, 0.92h, 1.0h) * (shimmerFres * _MiyukiWardrobeShimmerPulse * 1.15h);
                }
                col = MixFog(col, input.fogCoord);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "MToonOutline"
            Tags { "LightMode" = "MToonOutline" }
            Cull Front
            ZWrite On
            ZTest LEqual
            Offset 1, 1

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vertOutline
            #pragma fragment fragOutline
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "./MiyukiCharacterCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _ShadeColor;
                half _BumpScale;
                half _SpecMaskStrength;
                half _ShadingShiftFactor;
                half _ShadingToonyFactor;
                half _GiEqualization;
                half _ClearCoatStrength;
                half _MetallicSpecStrength;
                half4 _SpecColor;
                half4 _RimColor;
                half _RimFresnelPower;
                half _RimLift;
                half _BackRimBoost;
                half4 _EmissionColor;
                float _Cull;
                float _OutlineWidth;
                half4 _OutlineColor;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float4 color0 : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings { float4 pos : SV_POSITION; float widthWeight : TEXCOORD0; float fogCoord : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vertOutline(Attributes input)
            {
                Varyings o; UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.widthWeight = input.color0.a;
                o.pos = ComputeMiyukiOutlinePositionCS(input.positionOS.xyz, input.normalOS, input.tangentOS, input.color0, _OutlineWidth);
                o.fogCoord = ComputeFogFactor(o.pos.z);
                return o;
            }
            half4 fragOutline(Varyings input) : SV_Target
            {
                if (input.widthWeight <= 0.02) discard;
                return half4(MixFog(_OutlineColor.rgb, input.fogCoord), 1.0h);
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
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings ShadowPassVertex(Attributes input)
            {
                Varyings o; UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normWS = TransformObjectToWorldNormal(input.normalOS);
                o.positionCS = TransformWorldToHClip(ApplyShadowBias(posWS, normWS, _LightDirection));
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
            Cull [_Cull]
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

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Varyings DepthNormalsVertex(Attributes input) { Varyings o; UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o); o.positionCS = TransformObjectToHClip(input.positionOS.xyz); o.normalWS = TransformObjectToWorldNormal(input.normalOS); return o; }
            half4 DepthNormalsFragment(Varyings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target { return half4(NormalizeNormalPerPixel(input.normalWS * IS_FRONT_VFACE(facing, 1.0h, -1.0h)), 0.0); }
            ENDHLSL
        }
    }
    Fallback Off
}
