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

        _SpecMaskMap ("ZZZ Spec/Metal/AO/RampRow Mask (R=Metal, G=Gloss, B=AO, A=Row)", 2D) = "white" {}
        _SpecMaskStrength ("ZZZ SpecMask Influence", Range(0, 1)) = 0.0
        [Enum(Miyuki ZZZ RGBA,0,Genshin v7 ILM,1)] _SpecMaskLayout ("SpecMask / ILM Channel Layout", Float) = 0.0
        [NoScaleOffset] _RampLutTex ("Anime Shadow Ramp LUT (256x32)", 2D) = "white" {}
        _UseRampLut ("Use Shadow Ramp LUT", Range(0, 1)) = 0.0
        _RampRowId ("Ramp Material Row (0-7)", Range(0, 7)) = 3.0
        _ReceiveShadowStrength ("Soft Received Shadow Strength", Range(0, 1)) = 0.32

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
        _OutlineAlbedoTint ("Outline Albedo Tint", Range(0, 1)) = 0.78
        _OutlineTintPower ("Outline Albedo Tint Power", Range(0.25, 3.0)) = 1.15

        _MiyukiFabricTint ("Live Fabric Tint", Color) = (1, 1, 1, 1)
        _MiyukiFabricShadeTint ("Live Fabric Shade Tint", Color) = (1, 1, 1, 1)
        _MiyukiFabricWeaveMode ("Live Fabric Weave Mode (0=Smooth,1=Twill,2=Knit,3=Satin,4=Velvet)", Range(0, 4)) = 0.0
        _MiyukiFabricWeaveScale ("Live Fabric Weave UV Scale", Range(4, 96)) = 24.0
        _MiyukiFabricWeaveStrength ("Live Fabric Weave Strength", Range(0, 1)) = 0.0
        _MiyukiFabricSheen ("Live Fabric Sheen", Range(0, 1)) = 0.0
        _MiyukiFabricMetallicBoost ("Live Fabric Metallic Boost", Range(0, 1)) = 0.0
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
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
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
                half _SpecMaskLayout;
                half _UseRampLut;
                half _RampRowId;
                half _ReceiveShadowStrength;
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
                half _OutlineAlbedoTint;
                half _OutlineTintPower;
                half4 _MiyukiFabricTint;
                half4 _MiyukiFabricShadeTint;
                half _MiyukiFabricWeaveMode;
                half _MiyukiFabricWeaveScale;
                half _MiyukiFabricWeaveStrength;
                half _MiyukiFabricSheen;
                half _MiyukiFabricMetallicBoost;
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
                half3 litCol = baseTex.rgb * _MiyukiFabricTint.rgb;
                half3 shadeCol = min(litCol, (baseTex.rgb * _ShadeColor.rgb * 0.55h + shadeTex * 0.45h) * _MiyukiFabricShadeTint.rgb);

                if (_MiyukiFabricWeaveStrength > 0.005h && _MiyukiFabricWeaveMode > 0.5h)
                {
                    float2 wUv = input.uv * max(4.0, _MiyukiFabricWeaveScale);
                    half weavePattern = 0.0h;
                    if (_MiyukiFabricWeaveMode < 1.5h)
                    {
                        // CottonTwill: crisp diagonal twill ribs
                        weavePattern = (half)(sin((wUv.x + wUv.y) * 6.2831853) * 0.5 + sin((wUv.x - wUv.y * 0.25) * 12.56637) * 0.25);
                    }
                    else if (_MiyukiFabricWeaveMode < 2.5h)
                    {
                        // CozyKnit: chunky vertical knit columns + chevron V-stitch
                        float chev = abs(frac(wUv.x) - 0.5) * 2.0;
                        weavePattern = (half)(sin(wUv.x * 6.2831853) * 0.55 + sin((wUv.y + chev * 0.65) * 6.2831853) * 0.45);
                    }
                    else if (_MiyukiFabricWeaveMode < 3.5h)
                    {
                        // SilkSatin: fine diagonal anisotropic weave ripple
                        weavePattern = (half)(sin((wUv.x * 1.5 + wUv.y * 0.65) * 9.424778) * 0.6 + cos(wUv.y * 12.56637) * 0.25);
                    }
                    else
                    {
                        // VelvetSheen: soft fine micro-nap variation
                        weavePattern = (half)(sin(wUv.x * 15.70796) * cos(wUv.y * 15.70796));
                    }
                    half weaveMod = 1.0h + weavePattern * saturate(_MiyukiFabricWeaveStrength) * 0.14h;
                    litCol *= weaveMod;
                    shadeCol *= weaveMod;
                }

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
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                float3 L_raw = normalize(mainLight.direction);
                float3 L = GetCharacterKeyDirection(L_raw);

                // Backward-compatible 4-channel ZZZ SpecMask (Layout 0: R=Metal, G=Gloss, B=AO, A=RampRow)
                // and native Genshin/v7 ILM (Layout 1: R=Metal, G=ShadowLock/AO, B=Gloss, A=RampRow)
                half maskInfluence = saturate(_SpecMaskStrength);
                half4 rawSpecMask = half4(1.0h, 0.5h, 1.0h, 1.0h);
                half rowAlpha = 1.0h;
                if (maskInfluence > 0.005h)
                {
                    rawSpecMask = SAMPLE_TEXTURE2D(_SpecMaskMap, sampler_SpecMaskMap, input.uv);
                    // Sample Ramp Row ID at mip 0 to prevent mipmap averaging across adjacent material row boundaries
                    rowAlpha = SAMPLE_TEXTURE2D_LOD(_SpecMaskMap, sampler_SpecMaskMap, input.uv, 0).a;
                }
                half maskMetal = rawSpecMask.r;
                half maskGloss = (_SpecMaskLayout > 0.5h) ? rawSpecMask.b : rawSpecMask.g;
                half maskAo = (_SpecMaskLayout > 0.5h) ? rawSpecMask.g : rawSpecMask.b;
                half effectiveRampRow = _RampRowId;
                if (maskInfluence > 0.005h && rowAlpha < 0.95h)
                {
                    effectiveRampRow = (_SpecMaskLayout > 0.5h)
                        ? clamp(floor(rowAlpha * 8.0h), 0.0h, 7.0h)
                        : clamp(floor(rowAlpha * 9.0h), 0.0h, 7.0h);
                }
                half creaseAo = lerp(1.0h, saturate(maskAo), maskInfluence * 0.60h);

                // Soft received shadow attenuation (default 0.32 -> lerp(0.68, 1.0, shadowAtten)) folded cleanly into cel ramp
                half castShadowMask = saturate(mainLight.shadowAttenuation);
                half receivedShadow = lerp(1.0h - saturate(_ReceiveShadowStrength), 1.0h, castShadowMask);
                half ndotl = dot(N, L);
                half toony = min(_ShadingToonyFactor, 0.995h);
                half rawShadeStep = smoothstep(-1.0h + toony, 1.0h - toony, ndotl + _ShadingShiftFactor - (1.0h - creaseAo) * 0.18h);
                half shadeStep = rawShadeStep * receivedShadow;
                half3 legacySurface = lerp(shadeCol, litCol, shadeStep);
                half3 surfaceCol = legacySurface;
                if (_UseRampLut > 0.005h)
                {
                    half halfLambert = saturate((ndotl * 0.5h + 0.5h + _ShadingShiftFactor * 0.5h) * receivedShadow - (1.0h - creaseAo) * 0.18h);
                    half castShadowPull = (1.0h - castShadowMask) * saturate(_ReceiveShadowStrength) * lerp(1.25h, 0.85h, creaseAo);
                    half rampU = saturate(lerp(halfLambert, rawShadeStep, 0.45h) - castShadowPull);
                    half3 rampTint = EvaluateMiyukiAnimeRamp(rampU, effectiveRampRow);
                    half3 rampShadowTint = EvaluateMiyukiAnimeRamp(min(rampU, 0.22h), effectiveRampRow);
                    half3 rampShadeDetail = min(litCol, litCol * rampShadowTint * 0.82h + (shadeTex * _MiyukiFabricShadeTint.rgb) * 0.18h);
                    half3 rampSurface = lerp(rampShadeDetail, litCol * rampTint, shadeStep);
                    surfaceCol = lerp(legacySurface, rampSurface, saturate(_UseRampLut));
                }
                surfaceCol *= lerp(1.0h, creaseAo, 0.45h);

                // Optional pearl-pink clearcoat (3D fingernails) or ZZZ crisp metallic/enamel/crystal specular
                half effMetal = lerp(_MetallicSpecStrength, max(_MetallicSpecStrength, maskMetal * 1.15h), maskInfluence) + saturate(_MiyukiFabricMetallicBoost) * 0.72h;
                half effCoat = lerp(_ClearCoatStrength, max(_ClearCoatStrength, maskGloss * 0.72h), maskInfluence);
                if (effCoat > 0.01h || effMetal > 0.01h || _MiyukiFabricSheen > 0.005h)
                {
                    float3 H = SafeNormalize(L + V);
                    half ndoth = saturate(dot(N, H));
                    half glossExp = lerp(18.0h, 42.0h, lerp(0.35h, maskGloss, maskInfluence));
                    half coat = smoothstep(0.88h, 0.96h, ndoth) * effCoat * 0.65h;
                    // ZZZ-style crisp cel-stepped metallic highlight + tight Blinn-Phong sheen + grazing reflection
                    half metalBand = smoothstep(0.84h, 0.93h, ndoth) * 0.55h + pow(ndoth, glossExp) * 0.55h;
                    half metalFres = pow(saturate(1.0h - saturate(dot(N, V))), 3.5h) * 0.28h;
                    half3 metalTint = lerp(_SpecColor.rgb, max(_SpecColor.rgb, litCol * 1.25h), maskInfluence * maskMetal * 0.65h);
                    surfaceCol += _SpecColor.rgb * (coat * mainLight.color);
                    surfaceCol += metalTint * ((metalBand + metalFres) * effMetal) * mainLight.color;
                    if (_MiyukiFabricSheen > 0.005h)
                    {
                        half sheenPow = (_MiyukiFabricWeaveMode > 3.5h) ? 2.1h : 3.4h;
                        half sheenBase = max(1e-4h, saturate(1.0h - saturate(dot(N, V))));
                        half sheenFres = pow(sheenBase, sheenPow);
                        half satinGlint = (_MiyukiFabricWeaveMode > 2.5h && _MiyukiFabricWeaveMode < 3.5h) ? pow(max(1e-4h, ndoth), 14.0h) * 0.35h : 0.0h;
                        half3 sheenTint = lerp(litCol * 1.35h + half3(0.18h, 0.18h, 0.22h), half3(1.0h, 0.98h, 1.0h), 0.35h);
                        surfaceCol += sheenTint * ((sheenFres * 0.38h + satinGlint) * saturate(_MiyukiFabricSheen)) * mainLight.color;
                    }
                }

                half3 sh = SampleSH(N);
                half3 shEq = (SampleSH(float3(0, 1, 0)) + SampleSH(float3(0, -1, 0))) * 0.5h;
                half3 indirect = lerp(sh, shEq, _GiEqualization);
                half3 directLight = lerp(mainLight.color, max(mainLight.color, half3(0.76h, 0.78h, 0.86h)), _MiyukiCharKeyDir.w * 0.55h);
                half3 lumenBounce = EvaluateMiyukiAnimeLumenBounce(input.positionWS, N, GetNormalizedScreenSpaceUV(input.pos));
                half3 roomBounce = _MiyukiFillColor.rgb * 0.40h + lumenBounce;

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

                half3 col = surfaceCol * (directLight * 0.78h + indirect * 0.64h + min(roomBounce, half3(0.46h, 0.42h, 0.42h)));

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

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _ShadeColor;
                half _BumpScale;
                half _SpecMaskStrength;
                half _SpecMaskLayout;
                half _UseRampLut;
                half _RampRowId;
                half _ReceiveShadowStrength;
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
                half _OutlineAlbedoTint;
                half _OutlineTintPower;
                half4 _MiyukiFabricTint;
                half4 _MiyukiFabricShadeTint;
                half _MiyukiFabricWeaveMode;
                half _MiyukiFabricWeaveScale;
                half _MiyukiFabricWeaveStrength;
                half _MiyukiFabricSheen;
                half _MiyukiFabricMetallicBoost;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float4 color0 : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float widthWeight : TEXCOORD1; float fogCoord : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vertOutline(Attributes input)
            {
                Varyings o; UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.uv = TRANSFORM_TEX(input.uv, _MainTex);
                o.widthWeight = input.color0.a;
                o.pos = ComputeMiyukiOutlinePositionCS(input.positionOS.xyz, input.normalOS, input.tangentOS, input.color0, _OutlineWidth);
                o.fogCoord = ComputeFogFactor(o.pos.z);
                return o;
            }
            half4 fragOutline(Varyings input) : SV_Target
            {
                if (input.widthWeight <= 0.02) discard;
                half3 baseAlbedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).rgb * _Color.rgb * _MiyukiFabricTint.rgb;
                half3 outlineCol = ComputeTintedMiyukiOutlineColor(baseAlbedo, _OutlineColor.rgb, _OutlineAlbedoTint, _OutlineTintPower);
                return half4(MixFog(outlineCol, input.fogCoord), 1.0h);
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
