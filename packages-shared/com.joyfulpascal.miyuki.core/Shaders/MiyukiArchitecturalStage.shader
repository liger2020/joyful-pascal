Shader "JoyfulPascal/MiyukiArchitecturalStage"
{
    Properties
    {
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0, 2.0)) = 0.85
        _MetallicGlossMap ("Metallic (R) AO (G) Smoothness (A)", 2D) = "white" {}
        _Metallic ("Metallic", Range(0, 1)) = 0.0
        _Smoothness ("Smoothness", Range(0.02, 0.98)) = 0.42
        _OcclusionStrength ("Occlusion Strength", Range(0, 1)) = 0.60
        _EmissionMap ("Emission Map", 2D) = "black" {}
        [HDR] _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)

        [NoScaleOffset] _GiDayMap ("Cycles GI Day (UV2)", 2D) = "white" {}
        [NoScaleOffset] _GiSunsetMap ("Cycles GI Sunset (UV2)", 2D) = "white" {}
        [NoScaleOffset] _GiNightMap ("Cycles GI Night (UV2)", 2D) = "white" {}
        _GiStrength ("Cycles GI Strength", Range(0, 2.0)) = 0.95
        _UseBakedGi ("Use Cycles GI Maps", Range(0, 1)) = 0.0

        _CelBlend ("Cel-to-PBR Override (-1=Global)", Range(-1, 1)) = -1.0
        _IblIntensity ("IBL Reflection Intensity", Range(0, 2.0)) = 0.78
        _GlassMode ("Window Rain Glass Mode", Range(0, 1)) = 0.0
        _GlassOpacity ("Glass Base Opacity", Range(0, 1)) = 0.24
        _RainGlassIntensity ("Rain Streaks Override", Range(0, 1)) = 0.0
        _FogInfluence ("Atmospheric Fog Influence", Range(0, 1)) = 1.0
        _VistaMode ("Vista Mode (0=Arch, 1=Painted3Time, 2=BloomVeil)", Range(0, 2)) = 0.0
        _VistaExposure ("Vista Exposure", Range(0.2, 2.5)) = 1.0
        _SheerMode ("Sheer Curtain Translucency", Range(0, 1)) = 0.0

        _SrcBlend ("SrcBlend", Float) = 1.0
        _DstBlend ("DstBlend", Float) = 0.0
        _ZWrite ("ZWrite", Float) = 1.0
        _Cull ("Cull", Float) = 2.0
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
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            ZTest LEqual
            Cull [_Cull]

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
            #pragma shader_feature_local _NORMALMAP
            #pragma shader_feature_local _METALLICGLOSSMAP
            #pragma shader_feature_local _EMISSION

            #include "./MiyukiPbrCommon.hlsl"

            TEXTURE2D(_BaseMap);          SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);          SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);
            TEXTURE2D(_EmissionMap);      SAMPLER(sampler_EmissionMap);
            TEXTURE2D(_GiDayMap);         SAMPLER(sampler_GiDayMap);
            TEXTURE2D(_GiSunsetMap);      SAMPLER(sampler_GiSunsetMap);
            TEXTURE2D(_GiNightMap);       SAMPLER(sampler_GiNightMap);

            float4 _MiyukiGiWeights;
            float _MiyukiRoomRealismBlend;
            float _MiyukiRainGlassIntensity;
            float4 _MiyukiFogColor;
            float _MiyukiFogDensity;
            float _MiyukiFogHeightFalloff;
            float _MiyukiFogStartDist;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _BumpScale;
                half _Metallic;
                half _Smoothness;
                half _OcclusionStrength;
                half4 _EmissionColor;
                half _GiStrength;
                half _UseBakedGi;
                half _CelBlend;
                half _IblIntensity;
                half _GlassMode;
                half _GlassOpacity;
                half _RainGlassIntensity;
                half _FogInfluence;
                half _VistaMode;
                half _VistaExposure;
                half _SheerMode;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv0 : TEXCOORD0;
                float2 uv1 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv0 : TEXCOORD0;
                float2 uv1 : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                float3 normalWS : TEXCOORD3;
                float3 tangentWS : TEXCOORD4;
                float3 bitangentWS : TEXCOORD5;
                float3 viewDirWS : TEXCOORD6;
                float fogCoord : TEXCOORD7;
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
                o.uv0 = TRANSFORM_TEX(input.uv0, _BaseMap);
                o.uv1 = input.uv1;
                o.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                return o;
            }

            inline half3 ApplyArchitecturalFog(half3 col, float3 positionWS, float fogInfluence)
            {
                if (_MiyukiFogDensity <= 0.0001 || fogInfluence <= 0.001)
                {
                    return col;
                }
                float dist = max(0.0, distance(_WorldSpaceCameraPos, positionWS) - _MiyukiFogStartDist);
                float heightTerm = exp(-max(0.0, positionWS.y) * max(0.05, _MiyukiFogHeightFalloff));
                float fogFactor = saturate(1.0 - exp(-dist * _MiyukiFogDensity * (0.45 + 0.55 * heightTerm)));
                return lerp(col, (half3)_MiyukiFogColor.rgb, (half)(fogFactor * fogInfluence));
            }

            inline half3 EvaluateRainGlassStreaks(float2 uv, float3 N, float3 V, float rainIntensity, out half streakAlpha)
            {
                streakAlpha = 0.0h;
                if (rainIntensity <= 0.01)
                {
                    return half3(0.0h, 0.0h, 0.0h);
                }
                float2 grid = uv * float2(26.0, 9.5);
                float colId = floor(grid.x);
                float rand = frac(sin(colId * 127.1 + 31.7) * 43758.5453);
                float t = _Time.y * (0.55 + rand * 0.75) + rand * 17.0;
                float ySlide = frac(grid.y + t);
                float xOff = (frac(grid.x) - 0.5) + sin(grid.y * 5.0 + rand * 20.0) * 0.08;
                float dropHead = smoothstep(0.24, 0.02, length(float2(xOff * 1.4, (ySlide - 0.84) * 3.8)));
                float trail = smoothstep(0.16, 0.0, abs(xOff)) * smoothstep(0.15, 0.85, ySlide) * smoothstep(0.96, 0.82, ySlide) * 0.55;
                float mask = saturate((dropHead + trail) * rainIntensity);
                streakAlpha = (half)(mask * 0.42);
                half fresnel = (half)pow(1.0 - saturate(dot(N, V)), 2.2);
                return half3(0.86h, 0.93h, 1.0h) * (half)(mask * (0.35 + 0.55 * (float)fresnel));
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv0) * _BaseColor;
                half3 albedo = baseSample.rgb;

                #if defined(_NORMALMAP)
                    half3 nTS = UnpackNormalScaleSafe(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv0), _BumpScale);
                    float3 N = TransformTangentNormalToWorld(nTS, input.normalWS, input.tangentWS, input.bitangentWS);
                #else
                    float3 N = normalize(input.normalWS);
                #endif
                float3 V = normalize(input.viewDirWS);
                float2 screenUV = GetNormalizedScreenSpaceUV(input.pos);

                half metallic = _Metallic;
                half smoothness = _Smoothness;
                half texAo = 1.0h;
                #if defined(_METALLICGLOSSMAP)
                    half4 mg = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, input.uv0);
                    metallic = saturate(_Metallic * mg.r);
                    texAo = lerp(1.0h, mg.g, _OcclusionStrength);
                    smoothness = saturate(_Smoothness * mg.a);
                #endif

                half realism = _CelBlend >= 0.0h ? saturate(_CelBlend) : saturate((half)_MiyukiRoomRealismBlend);
                half ssao = SampleMiyukiSsao(screenUV, lerp(0.32h, 0.65h, realism));
                half occ = texAo * ssao;
                float roughness = clamp(1.0 - (float)smoothness, 0.06, 0.96);

                // Soft exterior bloom-coupled window/horizon atmospheric veil (_VistaMode == 2)
                if (_VistaMode > 1.5h)
                {
                    float3 w = _MiyukiGiWeights.xyz;
                    float wSum = w.x + w.y + w.z;
                    w = wSum > 0.001 ? (w / wSum) : float3(0.0, 0.0, 1.0);
                    // Linear HDR veil tints (keep Night deep cobalt so dark skylines stay crisp, never milky!)
                    half3 dayVeil = half3(0.74h, 0.82h, 0.94h);
                    half3 sunsetVeil = half3(0.95h, 0.46h, 0.18h);
                    half3 nightVeil = half3(0.05h, 0.09h, 0.22h);
                    half3 veilTint = (dayVeil * (half)w.x + sunsetVeil * (half)w.y + nightVeil * (half)w.z) * _BaseColor.rgb;
                    half edgeX = smoothstep(0.0h, 0.22h, min((half)input.uv0.x, 1.0h - (half)input.uv0.x));
                    half edgeY = smoothstep(0.0h, 0.24h, (half)input.uv0.y) * smoothstep(1.0h, 0.34h, (half)input.uv0.y);
                    half horizonBand = smoothstep(0.0h, 0.40h, (half)input.uv0.y) * smoothstep(0.96h, 0.18h, (half)input.uv0.y);
                    half veilMask = saturate((edgeY * 0.40h + horizonBand * 0.60h) * edgeX);
                    half nightDamp = lerp(1.0h, 0.72h, (half)w.z);
                    half veilAlpha = saturate(_GlassOpacity * veilMask * nightDamp);
                    return half4(veilTint * (_VistaExposure * 1.05h), veilAlpha);
                }

                // Painted 3-time-of-day anime city panorama (_VistaMode == 1; reuses _Gi* samplers with zero extra slots)
                if (_VistaMode > 0.5h)
                {
                    float2 vistaUv = clamp(input.uv0, float2(0.001, 0.001), float2(0.999, 0.999));
                    float3 w = _MiyukiGiWeights.xyz;
                    float wSum = w.x + w.y + w.z;
                    w = wSum > 0.001 ? (w / wSum) : float3(0.0, 0.0, 1.0);
                    half3 vDay = SAMPLE_TEXTURE2D(_GiDayMap, sampler_GiDayMap, vistaUv).rgb;
                    half3 vSunset = SAMPLE_TEXTURE2D(_GiSunsetMap, sampler_GiSunsetMap, vistaUv).rgb;
                    half3 vNight = SAMPLE_TEXTURE2D(_GiNightMap, sampler_GiNightMap, vistaUv).rgb;
                    half3 vistaCol = (vDay * (half)w.x + vSunset * (half)w.y + vNight * (half)w.z) * _VistaExposure;

                    if (w.z > 0.25 && vistaUv.y > 0.56)
                    {
                        float2 starGrid = floor(float2(vistaUv.x * 220.0, vistaUv.y * 110.0));
                        float starHash = frac(sin(dot(starGrid, float2(127.1, 311.7))) * 43758.5453);
                        float2 starLocal = frac(float2(vistaUv.x * 220.0, vistaUv.y * 110.0)) - 0.5;
                        float twinkle = 0.55 + 0.45 * sin(_Time.y * 2.2 + starHash * 42.0);
                        float starMask = step(0.992, starHash) * smoothstep(0.36, 0.08, length(starLocal));
                        vistaCol += half3(0.92h, 0.96h, 1.0h) * (half)(starMask * twinkle * w.z * 0.42);
                    }

                    // Linear-calibrated atmospheric perspective horizon mist (keeps Night deep indigo, never washing out to grey!)
                    half horizonMist = smoothstep(0.50h, 0.20h, (half)vistaUv.y) * smoothstep(0.02h, 0.26h, (half)vistaUv.y);
                    half3 periodMist = half3(0.55h, 0.68h, 0.86h) * (half)w.x
                        + half3(0.76h, 0.40h, 0.22h) * (half)w.y
                        + half3(0.03h, 0.05h, 0.13h) * (half)w.z;
                    half3 mistTint = lerp(periodMist, (half3)_MiyukiFogColor.rgb, _MiyukiFogDensity > 0.001 ? 0.55h : 0.0h);
                    half mistAmount = horizonMist * lerp(0.08h, 0.035h, (half)w.z);
                    vistaCol = lerp(vistaCol, max(vistaCol, mistTint * 0.65h), mistAmount);
                    vistaCol = ApplyArchitecturalFog(vistaCol, input.positionWS, _FogInfluence * 0.16);
                    vistaCol = MixFog(vistaCol, input.fogCoord);
                    return half4(vistaCol, 1.0h);
                }

                // Backlit sheer pleated window curtains (_SheerMode == 1)
                if (_SheerMode > 0.5h)
                {
                    float3 w = _MiyukiGiWeights.xyz;
                    float wSum = w.x + w.y + w.z;
                    w = wSum > 0.001 ? (w / wSum) : float3(0.0, 0.0, 1.0);
                    half3 backTint = half3(0.84h, 0.89h, 0.96h) * (half)w.x
                        + half3(0.98h, 0.54h, 0.26h) * (half)w.y
                        + half3(0.14h, 0.20h, 0.38h) * (half)w.z;
                    half ndotvSheer = saturate(abs(dot(N, V)));
                    half pleatRim = pow(1.0h - ndotvSheer, 1.6h);
                    half voileWeave = 0.90h + 0.10h * (half)sin(input.uv0.x * 38.0);
                    half sideFeather = smoothstep(0.0h, 0.12h, min((half)input.uv0.x, 1.0h - (half)input.uv0.x));
                    half hemFeather = smoothstep(0.0h, 0.05h, (half)input.uv0.y);
                    half3 shSheer = max(SampleSH(N), half3(0.10h, 0.10h, 0.14h));
                    half3 sheerCol = albedo * voileWeave * (shSheer * 0.80h + backTint * (0.62h + 0.38h * pleatRim));
                    half sheerAlpha = saturate((_GlassOpacity + pleatRim * 0.18h) * lerp(0.28h, 1.0h, sideFeather) * lerp(0.60h, 1.0h, hemFeather));
                    sheerCol = MixFog(sheerCol, input.fogCoord);
                    return half4(sheerCol, sheerAlpha);
                }

                // Rain-streaked glass mode (used on Modern Loft & Cafe Window glazing)
                if (_GlassMode > 0.5h)
                {
                    float rainAmt = max((float)_RainGlassIntensity, _MiyukiRainGlassIntensity);
                    half streakAlpha;
                    half3 rainGlint = EvaluateRainGlassStreaks(input.uv0, N, V, rainAmt, streakAlpha);
                    float ndotv = saturate(dot(N, V));
                    float fresnel = 0.05 + 0.95 * pow(1.0 - ndotv, 4.0);
                    float3 R = reflect(-V, N);
                    half3 envRefl = GlossyEnvironmentReflection((half3)R, input.positionWS, 0.14h, 1.0h, screenUV);
                    half3 glassCol = albedo * 0.45h + envRefl * (half)(fresnel * (0.45 + 0.45 * (float)realism)) + rainGlint;
                    glassCol = ApplyArchitecturalFog(glassCol, input.positionWS, _FogInfluence * 0.5);
                    half alpha = saturate(_GlassOpacity + (half)(fresnel * 0.32) + streakAlpha);
                    return half4(glassCol, alpha);
                }

                float3 F0 = lerp(float3(0.04, 0.04, 0.04), (float3)albedo, (float)metallic);
                float ndotv = saturate(dot(N, V));
                float3 kS = MiyukiFresnelSchlickRoughness(F0, ndotv, roughness);
                float3 kD = (1.0 - kS) * (1.0 - (float)metallic);

                // Main directional light
                Light mainLight = GetMiyukiMainLight(input.positionWS);
                float3 L = normalize(mainLight.direction);
                float rawNdotL = dot(N, L);
                float pbrDiff = saturate(rawNdotL);
                float celDiff = smoothstep(-0.08, 0.24, rawNdotL) * 0.82 + 0.18;
                float diffTerm = lerp(celDiff, pbrDiff, (float)realism);
                half shadowAtten = lerp(lerp(0.50h, 0.22h, realism), 1.0h, mainLight.shadowAttenuation) * mainLight.distanceAttenuation;

                float3 mainSpec = EvaluateGGXSpecular(N, V, L, F0, roughness) * lerp(0.45, 1.0, (float)realism);
                half3 direct = ((half3)kD * albedo * (half)diffTerm + (half3)mainSpec) * mainLight.color * shadowAtten;

                // URP 17.6 Forward+ clustered additional lights with Light Layers + soft shadows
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
                            float addRaw = dot(N, addL);
                            float addDiff = lerp(smoothstep(-0.05, 0.35, addRaw) * 0.85 + 0.15, saturate(addRaw), (float)realism);
                            half addAtten = addLight.distanceAttenuation * lerp(0.30h, 1.0h, addLight.shadowAttenuation);
                            float3 addSpec = EvaluateGGXSpecular(N, V, addL, F0, roughness) * lerp(0.50, 1.0, (float)realism);
                            direct += ((half3)kD * albedo * (half)addDiff + (half3)addSpec) * addLight.color * addAtten;
                        }
                    LIGHT_LOOP_END
                #endif

                // Indirect GI: Cycles OIDN baked Day/Sunset/Night lightmap (UV2) blended with SH & Forward+ IBL
                half3 shGi = max(SampleSH(N), half3(0.08h, 0.08h, 0.10h));
                half3 indirectDiffuse;
                if (_UseBakedGi > 0.5h)
                {
                    float3 w = _MiyukiGiWeights.xyz;
                    float wSum = w.x + w.y + w.z;
                    w = wSum > 0.001 ? (w / wSum) : float3(0.0, 0.0, 1.0);
                    half3 giDay = SAMPLE_TEXTURE2D(_GiDayMap, sampler_GiDayMap, input.uv1).rgb;
                    half3 giSunset = SAMPLE_TEXTURE2D(_GiSunsetMap, sampler_GiSunsetMap, input.uv1).rgb;
                    half3 giNight = SAMPLE_TEXTURE2D(_GiNightMap, sampler_GiNightMap, input.uv1).rgb;
                    half3 bakedGi = giDay * (half)w.x + giSunset * (half)w.y + giNight * (half)w.z;
                    indirectDiffuse = (half3)kD * albedo * lerp(shGi, bakedGi * _GiStrength + shGi * 0.18h, 0.85h) * occ;
                }
                else
                {
                    indirectDiffuse = (half3)kD * albedo * shGi * occ;
                }

                float3 R = reflect(-V, N);
                half3 envSpec = GlossyEnvironmentReflection((half3)R, input.positionWS, (half)roughness, occ, screenUV);
                half3 indirectSpec = envSpec * (half3)kS * (_IblIntensity * lerp(0.58h, 1.05h, realism));

                half3 emission = half3(0.0h, 0.0h, 0.0h);
                #if defined(_EMISSION)
                    emission = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv0).rgb * _EmissionColor.rgb;
                #else
                    emission = _EmissionColor.rgb;
                #endif

                half3 col = direct + indirectDiffuse + indirectSpec + emission;
                col = ApplyArchitecturalFog(col, input.positionWS, _FogInfluence);
                col = MixFog(col, input.fogCoord);
                return half4(col, baseSample.a);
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
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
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
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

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
            half4 DepthNormalsFragment(Varyings input) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0h);
            }
            ENDHLSL
        }
    }
}
