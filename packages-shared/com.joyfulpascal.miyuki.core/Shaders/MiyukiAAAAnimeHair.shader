Shader "JoyfulPascal/AAAAnimeHair"
{
    Properties
    {
        _Color ("Base Color", Color) = (1, 1, 1, 1)
        _MainTex ("Base Map", 2D) = "white" {}
        _ShadeColor ("Shade Color", Color) = (0.24, 0.28, 0.45, 1)
        _ShadeTex ("Shade Map", 2D) = "white" {}
        [Normal] _BumpMap ("Hair Strand Normal Map (2K)", 2D) = "bump" {}
        _BumpScale ("Strand Normal Scale", Range(0, 2.0)) = 0.68
        [NoScaleOffset] _RampLutTex ("Anime Shadow Ramp LUT (256x32)", 2D) = "white" {}
        _UseRampLut ("Use Shadow Ramp LUT", Range(0, 1)) = 0.0
        _RampRowId ("Ramp Material Row (0-7)", Range(0, 7)) = 1.0

        _ShadingShiftFactor ("Shading Shift", Range(-1, 1)) = -0.04
        _ShadingToonyFactor ("Shading Toony", Range(0, 1)) = 0.85
        _GiEqualization ("GI Equalization", Range(0, 1)) = 0.38

        _SpecColor ("Angel-Ring Specular Color", Color) = (0.64, 0.76, 1.0, 1)
        _AnisoShiftPrimary ("Kajiya-Kay Primary Shift", Range(-1, 1)) = 0.02
        _AnisoPowerPrimary ("Kajiya-Kay Primary Power", Range(4, 128)) = 38.0
        _AnisoStrength ("Angel-Ring Specular Strength", Range(0, 1.5)) = 0.72
        _SecondarySheenColor ("HSR Secondary Silk Sheen", Color) = (0.36, 0.44, 0.84, 1)
        _StrandAnisoPerturb ("Strand Normal Angel-Ring Breakup", Range(0, 0.6)) = 0.28
        _BackfaceDarken ("Inner Hair Backface Shade", Range(0.2, 1.0)) = 0.45

        _RimColor ("Rim Color", Color) = (0.24, 0.44, 0.76, 1)
        _RimFresnelPower ("Rim Fresnel Power", Range(1, 16)) = 4.4
        _RimLift ("Rim Lift", Range(0, 1)) = 0.026

        _OutlineWidth ("Outline Width", Range(0, 0.02)) = 0.00055
        _OutlineColor ("Outline Color", Color) = (0.04, 0.05, 0.14, 1)
        _OutlineAlbedoTint ("Outline Albedo Tint", Range(0, 1)) = 0.72
        _OutlineTintPower ("Outline Albedo Tint Power", Range(0.25, 3.0)) = 0.90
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

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _ShadeColor;
                half _BumpScale;
                half _UseRampLut;
                half _RampRowId;
                half _ShadingShiftFactor;
                half _ShadingToonyFactor;
                half _GiEqualization;
                half4 _SpecColor;
                half _AnisoShiftPrimary;
                half _AnisoPowerPrimary;
                half _AnisoStrength;
                half4 _SecondarySheenColor;
                half _StrandAnisoPerturb;
                half _BackfaceDarken;
                half4 _RimColor;
                half _RimFresnelPower;
                half _RimLift;
                float _OutlineWidth;
                half4 _OutlineColor;
                half _OutlineAlbedoTint;
                half _OutlineTintPower;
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

            half4 frag(Varyings input, FRONT_FACE_TYPE facing : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 baseTex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv) * _Color;
                half3 shadeTex = SAMPLE_TEXTURE2D(_ShadeTex, sampler_ShadeTex, input.uv).rgb * _ShadeColor.rgb;
                half3 litCol = baseTex.rgb;
                half3 shadeCol = min(litCol, litCol * _ShadeColor.rgb * 0.70h + shadeTex * 0.30h);

                float3 N_geo = normalize(input.normalWS);
                bool isBackface = IS_FRONT_VFACE(facing, false, true);
                if (isBackface) N_geo = -N_geo;
                float3 V = normalize(input.viewDirWS);

                // Sample 2K hair strand normal map cleanly with orthonormalized TBN
                half3 nTS = half3(0.0h, 0.0h, 1.0h);
                float3 N = N_geo;
                if (!isBackface && _BumpScale > 0.01h)
                {
                    nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                    float tLenSq = dot(input.tangentWS, input.tangentWS);
                    float bLenSq = dot(input.bitangentWS, input.bitangentWS);
                    if (tLenSq > 0.0001 && bLenSq > 0.0001)
                    {
                        float3 T_ws = SafeNormalize(input.tangentWS - N_geo * dot(N_geo, input.tangentWS));
                        float3 B_ws = SafeNormalize(input.bitangentWS - N_geo * dot(N_geo, input.bitangentWS));
                        float3 N_bump = SafeNormalize(T_ws * nTS.x + B_ws * nTS.y + N_geo * nTS.z);
                        // Gentle blend keeps anime cel steps clean and anti-aliased while showing strand ribbons
                        N = SafeNormalize(lerp(N_geo, N_bump, 0.24));
                    }
                }

                float3 headFwd, headRight, headUp;
                GetCalibratedHeadBasis(headFwd, headRight, headUp);

                Light mainLight = GetMainLight();
                float3 L_raw = normalize(mainLight.direction);
                float3 L = GetCharacterKeyDirection(L_raw);

                half dotNL = dot(N, L);
                half toony = min(_ShadingToonyFactor, 0.995h);
                half shadeStep = smoothstep(-1.0h + toony, 1.0h - toony, dotNL + _ShadingShiftFactor);
                half3 legacySurface = lerp(shadeCol, litCol, shadeStep);
                half3 surfaceCol = legacySurface;
                if (_UseRampLut > 0.005h)
                {
                    half hairRampU = saturate(lerp(dotNL * 0.5h + 0.5h + _ShadingShiftFactor * 0.5h, shadeStep, 0.50h));
                    half3 rampTint = EvaluateMiyukiAnimeRamp(hairRampU, _RampRowId);
                    half3 rampShadeDetail = min(litCol, litCol * rampTint * 0.78h + shadeTex * 0.22h);
                    half3 rampSurface = lerp(rampShadeDetail, litCol * rampTint, shadeStep);
                    surfaceCol = lerp(legacySurface, rampSurface, saturate(_UseRampLut));
                }

                // Dual-lobe silky HSR Kajiya-Kay anisotropic angel-ring (evaluated on smooth N_geo + 2K strand normal breakup)
                half3 hairSpecAdd = half3(0.0h, 0.0h, 0.0h);
                if (!isBackface)
                {
                    float3 B_uv = dot(input.bitangentWS, input.bitangentWS) > 0.001
                        ? normalize(input.bitangentWS)
                        : normalize(cross(N_geo, headRight));
                    float3 strandFlow = normalize(lerp(-headUp, B_uv, 0.18));
                    float strandShift = clamp((nTS.x * 0.28 + nTS.y * 0.10) * _StrandAnisoPerturb, -0.14, 0.14);
                    float scallop = 0.032 * cos(input.uv.x * 16.0) + 0.014 * sin(input.uv.x * 28.0) + strandShift;
                    float3 H = SafeNormalize(L + V);

                    // Primary crisp HSR angel-ring ribbon across bangs & crown
                    float3 T_primary = normalize(strandFlow + N_geo * (_AnisoShiftPrimary + scallop));
                    float dotTH1 = dot(T_primary, H);
                    float sinTH1 = sqrt(max(0.0, 1.0 - dotTH1 * dotTH1));
                    float aniso1 = pow(sinTH1, max(8.0, _AnisoPowerPrimary));
                    float crownWeight = saturate(dot(N_geo, headUp) * 0.35 + 0.72);
                    float angelRing = smoothstep(0.24, 0.72, aniso1) * crownWeight * saturate(shadeStep * 0.55 + 0.45);

                    // Tight secondary sapphire-violet silk sheen ribbon right below primary halo (never washes whole head!)
                    float3 T_secondary = normalize(strandFlow + N_geo * (_AnisoShiftPrimary - 0.16 + scallop * 0.55));
                    float dotTH2 = dot(T_secondary, H);
                    float sinTH2 = sqrt(max(0.0, 1.0 - dotTH2 * dotTH2));
                    float aniso2 = pow(sinTH2, 22.0);
                    float silkLobe = smoothstep(0.35, 0.82, aniso2) * saturate(shadeStep * 0.50 + 0.50);

                    // Subtle lock-rib lustre from 2K hair strand normal map
                    half strandRib = saturate(abs(nTS.x) * 0.45h) * (0.30h + 0.70h * shadeStep);

                    hairSpecAdd += _SpecColor.rgb * (angelRing * _AnisoStrength * 0.58h);
                    hairSpecAdd += _SecondarySheenColor.rgb * (silkLobe * _AnisoStrength * 0.22h + strandRib * 0.032h);
                }
                else
                {
                    half3 backfaceBase = (_UseRampLut > 0.005h)
                        ? lerp(shadeCol, litCol * EvaluateMiyukiAnimeRamp(0.0h, _RampRowId), saturate(_UseRampLut))
                        : shadeCol;
                    surfaceCol = backfaceBase * _BackfaceDarken;
                }

                half3 sh = SampleSH(N);
                half3 shEq = (SampleSH(float3(0, 1, 0)) + SampleSH(float3(0, -1, 0))) * 0.5h;
                half3 indirect = lerp(sh, shEq, _GiEqualization);
                half3 directLight = lerp(mainLight.color, max(mainLight.color, half3(0.76h, 0.80h, 0.92h)), _MiyukiCharKeyDir.w * 0.65h);
                half3 lumenBounce = EvaluateMiyukiAnimeLumenBounce(input.positionWS, N, GetNormalizedScreenSpaceUV(input.pos)) * 0.72h;
                half3 roomBounce = _MiyukiFillColor.rgb * 0.32h + lumenBounce;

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
                        half addWeight = saturate(dot(N, addLight.direction) * 0.35h + 0.65h) * addLight.distanceAttenuation;
                        roomBounce += addLight.color * (addWeight * 0.16h);
                    }
                LIGHT_LOOP_END
                #endif

                half3 col = surfaceCol * (directLight * 0.76h + indirect * 0.54h + min(roomBounce, half3(0.30h, 0.28h, 0.32h)));
                col += hairSpecAdd * max(directLight, half3(0.55h, 0.58h, 0.72h));

                if (!isBackface)
                {
                    // Crisp ZZZ silhouette rim + restrained midnight-sapphire edge fresnel
                    col += EvaluateDepthRejectedSilhouetteRim(input.pos, N, V, L_raw, _RimColor.rgb, _RimFresnelPower, _RimLift, 2.0h);
                    half edgeFres = pow(saturate(1.0h - saturate(dot(N_geo, V))), 5.2h);
                    col += _SecondarySheenColor.rgb * (edgeFres * 0.08h);
                }

                col = MixFog(col, input.fogCoord);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "MiyukiHairMask"
            Tags { "LightMode" = "MiyukiHairMask" }
            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vertMask
            #pragma fragment fragMask
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 pos : SV_POSITION; float eyeDepth : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vertMask(Attributes input)
            {
                Varyings o; UNITY_SETUP_INSTANCE_ID(input); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                o.pos = posInputs.positionCS;
                o.eyeDepth = -posInputs.positionVS.z;
                return o;
            }

            half4 fragMask(Varyings input) : SV_Target
            {
                float encoded = saturate(input.eyeDepth / 16.0);
                return half4(encoded, encoded, encoded, 1.0h);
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
                half _UseRampLut;
                half _RampRowId;
                half _ShadingShiftFactor;
                half _ShadingToonyFactor;
                half _GiEqualization;
                half4 _SpecColor;
                half _AnisoShiftPrimary;
                half _AnisoPowerPrimary;
                half _AnisoStrength;
                half4 _SecondarySheenColor;
                half _StrandAnisoPerturb;
                half _BackfaceDarken;
                half4 _RimColor;
                half _RimFresnelPower;
                half _RimLift;
                float _OutlineWidth;
                half4 _OutlineColor;
                half _OutlineAlbedoTint;
                half _OutlineTintPower;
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
                half3 baseAlbedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).rgb * _Color.rgb;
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
            Cull Off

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
            Cull Off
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
            Cull Off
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
