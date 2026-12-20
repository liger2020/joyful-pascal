Shader "JoyfulPascal/AnimeCelToon"
{
    Properties
    {
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0, 2)) = 0.0
        _ShadeColor ("Shade Color", Color) = (0.64, 0.68, 0.80, 1)
        _CelThreshold ("Cel Step Threshold", Range(-0.5, 0.8)) = 0.06
        _CelSmoothness ("Cel Step Softness", Range(0.005, 0.35)) = 0.045
        _ReceiveShadows ("Receive Shadows", Range(0, 1)) = 0.65

        _SpecColor ("Anime Specular Color", Color) = (1, 0.98, 0.94, 1)
        _SpecSize ("Specular Band Threshold", Range(0.5, 0.999)) = 0.92
        _SpecIntensity ("Specular Intensity", Range(0, 1.5)) = 0.22

        _RimColor ("Anime Rim Color", Color) = (0.45, 0.85, 0.95, 1)
        _RimPower ("Rim Fresnel Power", Range(1.0, 12.0)) = 4.2
        _RimIntensity ("Rim Intensity", Range(0, 1.5)) = 0.25
        _VelvetSheen ("Velvet / Curtain Sheen", Range(0, 1.5)) = 0.0

        _EmissionMap ("Emission Map", 2D) = "white" {}
        [HDR] _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)

        _OutlineWidth ("Outline Width (m)", Range(0, 0.01)) = 0.0016
        _OutlineColor ("Outline Color", Color) = (0.08, 0.10, 0.16, 1)

        _Surface ("Surface Type (0=Opaque, 1=Transparent)", Float) = 0
        _Cull ("Cull Mode", Float) = 2
        _SrcBlend ("Src Blend", Float) = 1
        _DstBlend ("Dst Blend", Float) = 0
        _ZWrite ("ZWrite", Float) = 1

        _SkyGradientMode ("Sky Gradient Mode (0=Off, 1=Legacy, 2=PaintedVista)", Float) = 0
        _GlassMode ("Window Glass Mode", Float) = 0
        _VistaRefractMap ("Vista Refract Source", 2D) = "black" {}
        _VistaBlendMap ("Vista Blend Target", 2D) = "black" {}
        _VistaBlend ("Vista Blend Factor", Range(0, 1)) = 0
        _HoloGlassMode ("Frameless Holo Mode", Float) = 0
        _HoloSpinSpeed ("Holo UV Spin Speed (rad/s)", Float) = 0
        _LightConeMode ("Emitter Cone / Light Shaft Mode", Float) = 0
        _SoftDecalMode ("Contact Shadow Decal Mode", Float) = 0
        _TeaLiquidMode ("Translucent Tea Liquid Mode", Float) = 0

        _UseGiLightmap ("Use Full-Room GI Lightmap (UV2)", Float) = 0
        _GiDayMap ("GI Lightmap Day", 2D) = "white" {}
        _GiSunsetMap ("GI Lightmap Sunset", 2D) = "white" {}
        _GiNightMap ("GI Lightmap Night", 2D) = "white" {}

        _SkyTopColor ("Sky Top Color", Color) = (0.10, 0.16, 0.36, 1)
        _SkyHorizonColor ("Sky Horizon Color", Color) = (0.58, 0.56, 0.78, 1)
        _SkySunMoonColor ("Sky Sun/Moon Glow Color", Color) = (1.0, 0.96, 0.84, 1)
        _SkyBuildingTint ("Sky Building Tint", Color) = (0.10, 0.13, 0.22, 1)
        _SkyStarIntensity ("Sky Star Intensity", Range(0, 2)) = 0.85
        _SkyWindowLightScale ("Sky Building Window Light Scale", Range(0, 1.5)) = 1.0
        _WeatherGlowColor ("Weather Bounce Glow Color", Color) = (0, 0, 0, 1)
        _WeatherGlowIntensity ("Weather Bounce Glow Intensity", Range(0, 2)) = 0
        _RainGlassIntensity ("Window Raindrop Intensity", Range(0, 1)) = 0
        _RainGlassSpeed ("Window Raindrop Speed", Range(0.2, 3.0)) = 1.15
        _RainPhase ("Window Raindrop Phase Offset", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }

            Cull [_Cull]
            Blend [_SrcBlend] [_DstBlend], One OneMinusSrcAlpha
            ZWrite [_ZWrite]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _LIGHT_LAYERS
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_EmissionMap);
            SAMPLER(sampler_EmissionMap);
            TEXTURE2D(_VistaRefractMap);
            SAMPLER(sampler_VistaRefractMap);
            TEXTURE2D(_VistaBlendMap);
            SAMPLER(sampler_VistaBlendMap);
            TEXTURE2D(_GiDayMap);
            SAMPLER(sampler_GiDayMap);
            TEXTURE2D(_GiSunsetMap);
            TEXTURE2D(_GiNightMap);

            half4 _MiyukiGiWeights;
            half _MiyukiRoomRealismBlend;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _EmissionMap_ST;
                half4 _BaseColor;
                half _BumpScale;
                half4 _ShadeColor;
                half _CelThreshold;
                half _CelSmoothness;
                half _ReceiveShadows;
                half4 _SpecColor;
                half _SpecSize;
                half _SpecIntensity;
                half4 _RimColor;
                half _RimPower;
                half _RimIntensity;
                half _VelvetSheen;
                half4 _EmissionColor;
                float _OutlineWidth;
                half4 _OutlineColor;
                float _Surface;
                float _SkyGradientMode;
                float _GlassMode;
                half _VistaBlend;
                float _HoloGlassMode;
                float _HoloSpinSpeed;
                float _LightConeMode;
                float _SoftDecalMode;
                float _TeaLiquidMode;
                float _UseGiLightmap;
                half4 _SkyTopColor;
                half4 _SkyHorizonColor;
                half4 _SkySunMoonColor;
                half4 _SkyBuildingTint;
                half _SkyStarIntensity;
                half _SkyWindowLightScale;
                half4 _WeatherGlowColor;
                half _WeatherGlowIntensity;
                half _RainGlassIntensity;
                half _RainGlassSpeed;
                float _RainPhase;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                float2 uv1 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 uvGi : TEXCOORD4;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 tangentWS : TEXCOORD5;
                float3 bitangentWS : TEXCOORD6;
                float fogCoord : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.positionHCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = normInputs.normalWS;
                output.tangentWS = normInputs.tangentWS;
                output.bitangentWS = normInputs.bitangentWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.uvGi = input.uv1;
                output.fogCoord = ComputeFogFactor(posInputs.positionCS.z);
                return output;
            }

            half3 EvaluateCelContribution(half3 baseAlb, half3 shadeAlb, half3 N, half3 V, Light light)
            {
                half ndotl = dot(N, light.direction);
                half atten = light.distanceAttenuation * lerp(1.0h, light.shadowAttenuation, _ReceiveShadows);
                half realism = saturate(_MiyukiRoomRealismBlend);
                half celRamp = smoothstep(_CelThreshold - _CelSmoothness, _CelThreshold + _CelSmoothness, ndotl * atten);
                half lambertWrap = saturate(ndotl * 0.5h + 0.5h) * atten;
                half ramp = lerp(celRamp, lambertWrap, realism);
                half3 lit = lerp(shadeAlb, baseAlb, ramp) * light.color;

                // Crisp anime cel specular band smoothly transitioning toward Blinn-Phong with _MiyukiRoomRealismBlend
                half3 H = (half3)SafeNormalize((float3)light.direction + (float3)V);
                half ndoth = saturate(dot(N, H));
                half celSpec = smoothstep(_SpecSize - 0.015h, _SpecSize + 0.015h, ndoth) * celRamp * _SpecIntensity;
                half pbrSpecPower = lerp(24.0h, 96.0h, saturate(_SpecSize));
                half pbrSpec = pow(max(ndoth, 0.0001h), pbrSpecPower) * saturate(ndotl) * atten * _SpecIntensity * 0.65h;
                half spec = lerp(celSpec, pbrSpec, realism);
                lit += _SpecColor.rgb * light.color * spec;
                return lit;
            }

            half3 SampleVistaBlended(float2 skyUv)
            {
                float2 suv = clamp(skyUv, float2(0.002, 0.002), float2(0.998, 0.998));
                half3 vistaA = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, suv).rgb;
                half3 vistaB = SAMPLE_TEXTURE2D(_VistaBlendMap, sampler_VistaBlendMap, suv).rgb;
                half3 vistaCol = lerp(vistaA, vistaB, saturate(_VistaBlend));
                half3 moodTint = lerp(half3(1.0h, 1.0h, 1.0h), _SkyHorizonColor.rgb * 1.15h + 0.14h, 0.10h);
                return vistaCol * moodTint;
            }

            half3 SampleGlassVistaBlended(float2 skyUv)
            {
                float2 suv = clamp(skyUv, float2(0.002, 0.002), float2(0.998, 0.998));
                half3 vistaA = SAMPLE_TEXTURE2D(_VistaRefractMap, sampler_VistaRefractMap, suv).rgb;
                half3 vistaB = SAMPLE_TEXTURE2D(_VistaBlendMap, sampler_VistaBlendMap, suv).rgb;
                half3 vistaCol = lerp(vistaA, vistaB, saturate(_VistaBlend));
                half3 moodTint = lerp(half3(1.0h, 1.0h, 1.0h), _SkyHorizonColor.rgb * 1.15h + 0.14h, 0.10h);
                return vistaCol * moodTint;
            }

            void EvaluateRainLayer(float2 uv, float2 gridScale, float speedMul, float seedOffset, float tRain, out float dropMask, out float2 dropNormal)
            {
                float2 scaled = uv * gridScale;
                float colIdx = floor(scaled.x);
                float colRand = frac(sin((colIdx + seedOffset) * 91.37) * 43758.5453);
                float yScroll = scaled.y + tRain * speedMul * (0.65 + colRand * 0.75) + colRand * 13.7;
                float cellIdY = floor(yScroll);
                float cellRand = frac(sin(dot(float2(colIdx, cellIdY), float2(127.1, 311.7)) + seedOffset) * 43758.5453);

                float2 cellUv = float2(frac(scaled.x) - 0.5, frac(yScroll));
                float wobble = sin((yScroll + colRand * 6.0) * 2.8) * 0.15;
                float dropX = cellUv.x - wobble;
                float headY = 0.24 + (cellRand - 0.5) * 0.10;
                float2 headVec = float2(dropX * 1.45, (cellUv.y - headY) * 2.35);
                float headR = length(headVec);
                float headMask = smoothstep(0.28, 0.16, headR) * step(0.22, cellRand);

                // Wet vertical streak trail behind droplet
                float trailHalfW = 0.075 * (1.0 - saturate((cellUv.y - headY) * 1.35));
                float trailMask = smoothstep(trailHalfW + 0.03, trailHalfW * 0.35, abs(dropX))
                    * smoothstep(headY, headY + 0.08, cellUv.y)
                    * smoothstep(0.95, 0.32, cellUv.y)
                    * 0.55 * step(0.22, cellRand);

                dropMask = saturate(headMask + trailMask);
                float2 headGrad = headMask * (-headVec / max(0.04, headR));
                float2 trailGrad = trailMask * float2(-dropX * 3.5, 0.25);
                dropNormal = headGrad + trailGrad;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 sampleUv = input.uv;
                if (_HoloGlassMode > 0.5h && abs(_HoloSpinSpeed) > 0.001)
                {
                    float ang = _Time.y * _HoloSpinSpeed;
                    float ca = cos(ang);
                    float sa = sin(ang);
                    float2 centered = sampleUv - 0.5;
                    sampleUv = float2(centered.x * ca - centered.y * sa, centered.x * sa + centered.y * ca) + 0.5;
                    if (sampleUv.x < 0.0 || sampleUv.x > 1.0 || sampleUv.y < 0.0 || sampleUv.y > 1.0)
                    {
                        return half4(0.0h, 0.0h, 0.0h, 0.0h);
                    }
                }

                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, sampleUv) * _BaseColor;
                half3 N = normalize(input.normalWS);
                if (_BumpScale > 0.01h)
                {
                    float tLenSq = dot(input.tangentWS, input.tangentWS);
                    float bLenSq = dot(input.bitangentWS, input.bitangentWS);
                    if (tLenSq > 0.0001 && bLenSq > 0.0001)
                    {
                        // URP's UnpackNormalScale dispatches via UnpackNormalMapRGorAG (a *= r),
                        // uniformly unpacking uncompressed linear RGB GLB normals, DXT5nm, and BC5 without heuristics.
                        half4 packedN = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, sampleUv);
                        half3 nTS = UnpackNormalScale(packedN, _BumpScale);
                        nTS.z = max(nTS.z, 0.45h);
                        nTS = normalize(nTS);
                        float3 N_geo = (float3)N;
                        float3 T_ws = SafeNormalize(input.tangentWS - N_geo * dot(N_geo, input.tangentWS));
                        float3 B_ws = SafeNormalize(input.bitangentWS - N_geo * dot(N_geo, input.bitangentWS));
                        N = (half3)SafeNormalize(T_ws * nTS.x + B_ws * nTS.y + N_geo * nTS.z);
                    }
                }
                half3 V = normalize(GetWorldSpaceViewDir(input.positionWS));
                half3 emTex = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, sampleUv).rgb;

                // 0A. Contact Shadow Soft Decal Mode (forearm mat decals & prop decals)
                if (_SoftDecalMode > 0.5h)
                {
                    float2 d = (input.uv - 0.5) * 2.0;
                    float r = length(d);
                    half falloff = pow(saturate(1.0h - (half)r), 2.15h);
                    return half4(_BaseColor.rgb, saturate(falloff * _BaseColor.a));
                }

                // 0B. Hologram Emitter Light Cone / Window Light Shaft Mode
                if (_LightConeMode > 0.5h)
                {
                    half vFade = pow(saturate(sin(saturate((half)input.uv.y) * 3.14159h)), 1.15h);
                    half edgeFade = pow(saturate(sin(saturate((half)input.uv.x) * 3.14159h)), 1.25h);
                    half viewSoft = pow(saturate(abs(dot(N, V))), 0.65h);
                    half a = saturate(vFade * edgeFade * lerp(0.65h, 1.0h, viewSoft) * _BaseColor.a);
                    half3 c = _BaseColor.rgb + _EmissionColor.rgb * 0.45h;
                    return half4(c, a);
                }

                // 0C. Translucent Amber Sencha Liquid Mode
                if (_TeaLiquidMode > 0.5h)
                {
                    float r = length((input.uv - 0.5) * 2.0);
                    half depthGrad = lerp(0.68h, 1.05h, smoothstep(0.25h, 0.95h, (half)r));
                    half meniscus = smoothstep(0.82h, 0.96h, (half)r) * 0.22h;
                    Light mainL = GetMainLight();
                    half3 H = (half3)SafeNormalize((float3)mainL.direction + (float3)V);
                    half teaSpec = smoothstep(0.91h, 0.97h, saturate(dot(N, H))) * 0.72h;
                    half3 teaCol = _BaseColor.rgb * depthGrad + half3(1.0h, 0.88h, 0.62h) * (teaSpec + meniscus);
                    return half4(teaCol, saturate(_BaseColor.a + teaSpec * 0.2h));
                }

                // 1. Frameless Floating Magic-CAD Holograms (Round L3: ~22% peak attenuation + soft edge falloff for face focal anchor)
                if (_HoloGlassMode > 0.5h)
                {
                    half fresnel = pow(saturate(1.0h - abs(dot(N, V))), _RimPower);
                    half scanline = 0.92h + 0.08h * sin(sampleUv.y * 150.0 - _Time.y * 2.4);
                    half edgeX = smoothstep(0.0h, 0.09h, min((half)input.uv.x, 1.0h - (half)input.uv.x));
                    half edgeY = smoothstep(0.0h, 0.09h, min((half)input.uv.y, 1.0h - (half)input.uv.y));
                    half edgeLumFade = lerp(0.54h, 1.0h, edgeX * edgeY);
                    half borderAlphaFade = smoothstep(0.0h, 0.035h, min(min((half)input.uv.x, 1.0h - (half)input.uv.x), min((half)input.uv.y, 1.0h - (half)input.uv.y)));
                    half3 holoCol = (tex.rgb * (0.70h * scanline) + emTex * (_EmissionColor.rgb * (0.78h * scanline)) + _RimColor.rgb * (fresnel * 0.24h)) * edgeLumFade;
                    return half4(holoCol, saturate(tex.a * lerp(0.45h, 1.0h, borderAlphaFade)));
                }

                // 2. Painted 2K Anime Skyline Vista Cross-Fade Mode
                if (_SkyGradientMode > 1.5h)
                {
                    half3 vistaCol = SampleVistaBlended(input.uv);
                    half skyV = saturate(input.uv.y);

                    // Soft figure-ground value-hierarchy composure in Sunset/Night so Miyuki's lit face remains focal anchor
                    half hierarchyDim = lerp(0.96h, 0.84h, saturate(_MiyukiGiWeights.y * 0.85h + _MiyukiGiWeights.z * 0.72h));
                    vistaCol = (vistaCol + vistaCol * _EmissionColor.rgb * 0.20h) * hierarchyDim;

                    if (_SkyStarIntensity > 0.45h && skyV > 0.46h)
                    {
                        float2 starGrid = floor(float2(input.uv.x * 180.0, skyV * 95.0));
                        float starHash = frac(sin(dot(starGrid, float2(127.1, 311.7))) * 43758.5453);
                        float2 starLocal = frac(float2(input.uv.x * 180.0, skyV * 95.0)) - 0.5;
                        float starTwinkle = 0.65 + 0.35 * sin((_Time.y + _RainPhase) * 2.4 + starHash * 40.0);
                        float starMask = step(0.990, starHash) * smoothstep(0.36, 0.08, length(starLocal));
                        vistaCol += half3(0.94h, 0.97h, 1.0h) * (starMask * starTwinkle * _SkyStarIntensity * 0.45h);
                    }

                    vistaCol += _WeatherGlowColor.rgb * (_WeatherGlowIntensity * 0.72h);
                    vistaCol = MixFog(vistaCol, input.fogCoord);
                    return half4(vistaCol, 1.0h);
                }

                // 2B. Skyline-Refracting Rain Glass Mode (when _RainGlassIntensity > 0.01 on Window_Glass)
                if (_RainGlassIntensity > 0.01h)
                {
                    float tRain = (_Time.y + _RainPhase) * _RainGlassSpeed;
                    float3 rayDir = normalize(input.positionWS - _WorldSpaceCameraPos);
                    float tHit = (-2.42 - input.positionWS.z) / (abs(rayDir.z) > 1e-4 ? rayDir.z : -1.0);
                    float3 hitWS = input.positionWS + rayDir * max(0.0, tHit);
                    float2 skyUv = float2((hitWS.x + 1.52) / 3.04, (hitWS.y - 0.60) / 2.00);

                    float dMask1, dMask2;
                    float2 dNorm1, dNorm2;
                    EvaluateRainLayer(input.uv, float2(24.0, 10.5), 1.0, 0.0, tRain, dMask1, dNorm1);
                    EvaluateRainLayer(input.uv + float2(0.37, 0.19), float2(38.0, 16.0), 0.78, 17.3, tRain, dMask2, dNorm2);

                    // Stationary micro condensation droplets
                    float2 microCell = input.uv * float2(68.0, 38.0);
                    float microHash = frac(sin(dot(floor(microCell), float2(12.9898, 78.233))) * 43758.5453);
                    float2 microLocal = frac(microCell) - 0.5;
                    float microR = length(microLocal);
                    float microMask = step(0.80, microHash) * smoothstep(0.26, 0.12, microR);
                    float2 microNorm = microMask * (-microLocal / max(0.05, microR)) * 0.45;

                    float totalDropMask = saturate(dMask1 + dMask2 * 0.80 + microMask * 0.55);
                    float2 totalNorm = dNorm1 + dNorm2 * 0.80 + microNorm;

                    // 5-tap blurred vista for misty wet window pane
                    float2 blurOff = float2(0.0065, 0.0095);
                    half3 blurVista = (
                        SampleGlassVistaBlended(skyUv) * 0.36h +
                        SampleGlassVistaBlended(skyUv + float2(blurOff.x, 0.0)) * 0.16h +
                        SampleGlassVistaBlended(skyUv - float2(blurOff.x, 0.0)) * 0.16h +
                        SampleGlassVistaBlended(skyUv + float2(0.0, blurOff.y)) * 0.16h +
                        SampleGlassVistaBlended(skyUv - float2(0.0, blurOff.y)) * 0.16h
                    );

                    // Sharp UV-refracted vista inside each droplet lens + specular droplet rim highlight
                    float2 refractUv = skyUv - totalNorm * 0.032;
                    half3 refractedVista = SampleGlassVistaBlended(refractUv) * 1.15h;

                    float normLen = length(totalNorm);
                    half3 dropN3 = normalize(half3(totalNorm.x, totalNorm.y, 0.65));
                    half specRim = pow(saturate(dot(dropN3, normalize(half3(0.35h, 0.78h, 0.52h)))), 10.0h) * saturate(normLen * 1.4h);
                    half edgeRim = smoothstep(0.20h, 0.65h, (half)normLen) * (1.0h - smoothstep(0.65h, 1.05h, (half)normLen));

                    half3 glassBase = lerp(blurVista * 0.88h + half3(0.03h, 0.06h, 0.10h), refractedVista, (half)totalDropMask);
                    half3 rimTint = lerp(half3(0.78h, 0.90h, 1.0h), _SkyHorizonColor.rgb * 0.7h + 0.35h, 0.45h);
                    glassBase += rimTint * ((specRim * 0.68h + edgeRim * 0.24h) * _RainGlassIntensity);
                    glassBase += _WeatherGlowColor.rgb * (_WeatherGlowIntensity * 0.20h);

                    half rainAlpha = saturate((0.15h + (half)totalDropMask * 0.66h + specRim * 0.24h) * _RainGlassIntensity);
                    half outA = lerp(0.08h, rainAlpha, _RainGlassIntensity);
                    glassBase = MixFog(glassBase, input.fogCoord);
                    return half4(glassBase, outA);
                }

                // 2C. Clear Window Glass Mode (subtle Fresnel reflection, zero duplicate-skyline ghosting)
                if (_GlassMode > 0.5h)
                {
                    half glassFresnel = pow(saturate(1.0h - abs(dot(N, V))), 3.2h);
                    half3 clearCol = lerp(_BaseColor.rgb, _SkyHorizonColor.rgb * 0.5h + 0.5h, 0.35h);
                    clearCol += _WeatherGlowColor.rgb * (_WeatherGlowIntensity * 0.20h);
                    half clearA = saturate(0.06h + glassFresnel * 0.16h);
                    clearCol = MixFog(clearCol, input.fogCoord);
                    return half4(clearCol, clearA);
                }

                // 3. Standard Stylized Anime Cel Stage + Full-Room GI Lightmaps + URP SSAO
                half3 baseAlb = tex.rgb;
                half3 shadeAlb = baseAlb * _ShadeColor.rgb;

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half3 col = EvaluateCelContribution(baseAlb, shadeAlb, N, V, mainLight);

                // Indirect GI: blend Cycles Day/Sunset/Night GI Lightmaps when _UseGiLightmap > 0.5, else SH
                half3 sh = SampleSH(N) * 0.42h;
                if (_UseGiLightmap > 0.5h)
                {
                    half3 giDay = SAMPLE_TEXTURE2D(_GiDayMap, sampler_GiDayMap, input.uvGi).rgb;
                    half3 giSun = SAMPLE_TEXTURE2D(_GiSunsetMap, sampler_GiDayMap, input.uvGi).rgb;
                    half3 giNgt = SAMPLE_TEXTURE2D(_GiNightMap, sampler_GiDayMap, input.uvGi).rgb;
                    half wSum = _MiyukiGiWeights.x + _MiyukiGiWeights.y + _MiyukiGiWeights.z;
                    half3 w = wSum > 0.01h ? (_MiyukiGiWeights.xyz / wSum) : half3(0.0h, 0.0h, 1.0h);
                    half3 giCol = giDay * w.x + giSun * w.y + giNgt * w.z;
                    half giStrength = _MiyukiGiWeights.w > 0.01h ? _MiyukiGiWeights.w : 0.85h;
                    col = col * lerp(half3(1.0h, 1.0h, 1.0h), giCol * 1.25h + 0.14h, giStrength * 0.65h)
                        + baseAlb * (giCol * 0.52h + sh * 0.35h);
                }
                else
                {
                    col += baseAlb * sh;
                }

                // Additional lights (shadowed flower desk lamp spot light + holo glow)
                #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                uint meshRenderingLayers = GetMeshRenderingLayer();
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = V;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionHCS);

                LIGHT_LOOP_BEGIN(lightCount)
                    Light addLight = GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1));
                    #ifdef _LIGHT_LAYERS
                    if (IsMatchingLightLayer(addLight.layerMask, meshRenderingLayers))
                    #endif
                    {
                        half addNdotL = saturate(dot(N, addLight.direction));
                        half addRamp = smoothstep(0.02h, 0.24h, addNdotL) * addLight.distanceAttenuation * addLight.shadowAttenuation;
                        col += baseAlb * addLight.color * (addRamp * 0.88h);
                    }
                LIGHT_LOOP_END
                #endif

                // Fresnel anime rim + optional Velvet/Twilight fabric sheen (curtains & bunny plushie)
                half ndotv = saturate(dot(N, V));
                half fresnel = pow(saturate(1.0h - ndotv), _RimPower);
                col += _RimColor.rgb * (fresnel * _RimIntensity);
                if (_VelvetSheen > 0.01h)
                {
                    half sheen = pow(saturate(1.0h - ndotv), 2.4h) * (0.45h + 0.55h * saturate(N.y * 0.5h + 0.5h));
                    col += lerp(baseAlb, half3(1.0h, 0.94h, 0.92h), 0.45h) * (sheen * _VelvetSheen * 0.28h);
                }

                // Emission (lamp shade, fairy lights, subtle self-glow accents)
                col += emTex * _EmissionColor.rgb;

                // URP Real-Time Screen-Space Ambient Occlusion on opaque stage props
                #if defined(_SCREEN_SPACE_OCCLUSION)
                if (_Surface < 0.5h && _SkyGradientMode < 0.5h)
                {
                    AmbientOcclusionFactor aoFactor = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(input.positionHCS));
                    col = lerp(col * _ShadeColor.rgb, col, lerp(1.0h, aoFactor.directAmbientOcclusion, 0.72h));
                }
                #endif

                // Legacy procedural skyline fallback (_SkyGradientMode == 1)
                if (_SkyGradientMode > 0.5h && _SkyGradientMode <= 1.5h)
                {
                    half skyV = saturate(input.uv.y);
                    half skyU = saturate(input.uv.x);
                    half maxC = max(tex.r, max(tex.g, tex.b));
                    bool isBuildingBody = (maxC < 0.28h) && (skyV < 0.38h);
                    bool isBuildingWin = (tex.r > 0.84h && tex.g > 0.72h && tex.b < 0.70h && skyV < 0.36h);

                    if (isBuildingBody)
                    {
                        col = _SkyBuildingTint.rgb + _WeatherGlowColor.rgb * (_WeatherGlowIntensity * 0.28h);
                    }
                    else if (isBuildingWin)
                    {
                        half3 litCol = lerp(_SkyBuildingTint.rgb * 1.15h, half3(1.0h, 0.88h, 0.60h), saturate(_SkyWindowLightScale));
                        col = litCol;
                    }
                    else
                    {
                        half3 skyGrad = lerp(_SkyHorizonColor.rgb, _SkyTopColor.rgb, pow(skyV, 0.72h));
                        half cloudWave = sin(skyU * 9.0h + 0.4h) * cos(skyV * 11.0h - 0.8h) + 0.35h * sin(skyU * 18.0h - skyV * 6.0h);
                        half cloudMask = smoothstep(0.28h, 0.85h, cloudWave) * smoothstep(0.18h, 0.42h, skyV) * smoothstep(0.88h, 0.55h, skyV);
                        skyGrad = lerp(skyGrad, lerp(_SkyHorizonColor.rgb, half3(1.0h, 0.96h, 0.98h), 0.45h), cloudMask * 0.32h);
                        float2 bodyCenter = float2(0.76, 0.74);
                        float bodyDist = distance(float2(skyU, skyV), bodyCenter);
                        half halo = pow(saturate(1.0h - bodyDist / 0.22h), 2.2h) * 0.42h;
                        half disc = smoothstep(0.044h, 0.036h, bodyDist);
                        skyGrad += _SkySunMoonColor.rgb * halo;
                        skyGrad = lerp(skyGrad, _SkySunMoonColor.rgb, disc * 0.92h);
                        skyGrad += _WeatherGlowColor.rgb * _WeatherGlowIntensity;
                        col = skyGrad;
                    }
                }

                half outAlpha = (_Surface > 0.5) ? tex.a : 1.0h;
                if (_WeatherGlowIntensity > 0.01h && _Surface > 0.5)
                {
                    col += _WeatherGlowColor.rgb * (_WeatherGlowIntensity * 0.35h);
                    outAlpha = saturate(outAlpha + _WeatherGlowIntensity * 0.06h);
                }

                col = MixFog(col, input.fogCoord);
                return half4(col, outAlpha);
            }
            ENDHLSL
        }

        Pass
        {
            Name "AnimeOutline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vertOutline
            #pragma fragment fragOutline
            #pragma target 3.0
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            half _MiyukiRoomRealismBlend;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _EmissionMap_ST;
                half4 _BaseColor;
                half _BumpScale;
                half4 _ShadeColor;
                half _CelThreshold;
                half _CelSmoothness;
                half _ReceiveShadows;
                half4 _SpecColor;
                half _SpecSize;
                half _SpecIntensity;
                half4 _RimColor;
                half _RimPower;
                half _RimIntensity;
                half _VelvetSheen;
                half4 _EmissionColor;
                float _OutlineWidth;
                half4 _OutlineColor;
                float _Surface;
                float _SkyGradientMode;
                float _GlassMode;
                half _VistaBlend;
                float _HoloGlassMode;
                float _HoloSpinSpeed;
                float _LightConeMode;
                float _SoftDecalMode;
                float _TeaLiquidMode;
                float _UseGiLightmap;
                half4 _SkyTopColor;
                half4 _SkyHorizonColor;
                half4 _SkySunMoonColor;
                half4 _SkyBuildingTint;
                half _SkyStarIntensity;
                half _SkyWindowLightScale;
                half4 _WeatherGlowColor;
                half _WeatherGlowIntensity;
                half _RainGlassIntensity;
                half _RainGlassSpeed;
                float _RainPhase;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float widthWeight : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vertOutline(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float outlineScale = saturate(1.0 - _MiyukiRoomRealismBlend);
                float baseW = (_Surface > 0.5 || _HoloGlassMode > 0.5 || _LightConeMode > 0.5 || _SoftDecalMode > 0.5 || _TeaLiquidMode > 0.5 || _OutlineWidth <= 0.00002 || outlineScale <= 0.00002) ? 0.0 : (_OutlineWidth * outlineScale);
                float weight = saturate(input.color.a);
                float width = baseW * weight;
                output.widthWeight = width;
                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                if (width > 0.00001)
                {
                    float3 normWS = TransformObjectToWorldNormal(input.normalOS);
                    float dist = distance(_WorldSpaceCameraPos, posWS);
                    float scaledW = width * clamp(dist * 0.55, 0.65, 2.2);
                    posWS += normWS * scaledW;
                }
                output.positionHCS = TransformWorldToHClip(posWS);
                return output;
            }

            half4 fragOutline(Varyings input) : SV_Target
            {
                if (_Surface > 0.5 || _HoloGlassMode > 0.5 || _LightConeMode > 0.5 || _SoftDecalMode > 0.5 || _TeaLiquidMode > 0.5 || _MiyukiRoomRealismBlend >= 0.9999h || input.widthWeight <= 0.00002) discard;
                return _OutlineColor;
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
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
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
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif
                output.positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                return output;
            }

            half4 ShadowPassFragment(Varyings input) : SV_Target
            {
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
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthOnlyVertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 DepthOnlyFragment(Varyings input) : SV_Target
            {
                return 0;
            }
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

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthNormalsVertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 DepthNormalsFragment(Varyings input) : SV_Target
            {
                return half4(NormalizeNormalPerPixel(input.normalWS), 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
