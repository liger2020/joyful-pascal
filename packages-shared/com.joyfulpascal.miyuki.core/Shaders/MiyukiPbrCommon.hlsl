#ifndef MIYUKI_PBR_COMMON_INCLUDED
#define MIYUKI_PBR_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "./MiyukiLumenMirrorCommon.hlsl"

inline half3 UnpackNormalScaleSafe(half4 packedNormal, half bumpScale)
{
    if (bumpScale <= 0.001h)
    {
        return half3(0.0h, 0.0h, 1.0h);
    }
    half3 nTS = UnpackNormalScale(packedNormal, bumpScale);
    half lenSq = dot(nTS, nTS);
    if (lenSq < 1e-5h)
    {
        return half3(0.0h, 0.0h, 1.0h);
    }
    return nTS * rsqrt(lenSq);
}

inline float3 TransformTangentNormalToWorld(
    half3 normalTS,
    float3 normalWS,
    float3 tangentWS,
    float3 bitangentWS)
{
    float3 N = normalize(normalWS);
    float tLenSq = dot(tangentWS, tangentWS);
    float bLenSq = dot(bitangentWS, bitangentWS);
    if (tLenSq < 1e-5 || bLenSq < 1e-5)
    {
        return N;
    }
    float3 T = SafeNormalize(tangentWS - N * dot(N, tangentWS));
    float3 B = SafeNormalize(bitangentWS - N * dot(N, bitangentWS));
    float3 bumped = T * normalTS.x + B * normalTS.y + N * normalTS.z;
    float bumpedLenSq = dot(bumped, bumped);
    return bumpedLenSq > 1e-5 ? bumped * rsqrt(bumpedLenSq) : N;
}

inline float MiyukiDistributionGGX(float ndoth, float roughness)
{
    float r = max(0.045, roughness);
    float a = r * r;
    float a2 = a * a;
    float denom = ndoth * ndoth * (a2 - 1.0) + 1.0;
    return a2 / max(1e-5, PI * denom * denom);
}

inline float MiyukiGeometrySmithGGX(float ndotl, float ndotv, float roughness)
{
    float r = max(0.045, roughness) + 1.0;
    float k = (r * r) * 0.125;
    float gl = ndotl / max(1e-5, ndotl * (1.0 - k) + k);
    float gv = ndotv / max(1e-5, ndotv * (1.0 - k) + k);
    return gl * gv;
}

inline float3 MiyukiFresnelSchlick(float3 F0, float cosTheta)
{
    return F0 + (1.0 - F0) * pow(saturate(1.0 - cosTheta), 5.0);
}

inline float3 MiyukiFresnelSchlickRoughness(float3 F0, float cosTheta, float roughness)
{
    float oneMinusRough = saturate(1.0 - roughness);
    float3 maxReflect = max(float3(oneMinusRough, oneMinusRough, oneMinusRough), F0);
    return F0 + (maxReflect - F0) * pow(saturate(1.0 - cosTheta), 5.0);
}

inline float3 EvaluateGGXSpecular(
    float3 N,
    float3 V,
    float3 L,
    float3 F0,
    float roughness)
{
    float ndotl = saturate(dot(N, L));
    float ndotv = max(1e-4, saturate(dot(N, V)));
    if (ndotl <= 1e-4)
    {
        return float3(0.0, 0.0, 0.0);
    }
    float3 H = SafeNormalize(L + V);
    float ndoth = saturate(dot(N, H));
    float vdoth = saturate(dot(V, H));

    float D = MiyukiDistributionGGX(ndoth, roughness);
    float G = MiyukiGeometrySmithGGX(ndotl, ndotv, roughness);
    float3 F = MiyukiFresnelSchlick(F0, vdoth);
    return (D * G * F) / max(1e-4, 4.0 * ndotv);
}

// Global calibrated PBR IBL hemisphere irradiance + tonemap compensation + shared char key dir
float4 _MiyukiPbrSkyIrradiance;
float4 _MiyukiPbrEquatorIrradiance;
float4 _MiyukiPbrGroundIrradiance;
float _MiyukiPbrTonemapComp;
float4 _MiyukiCharKeyDir;
float4 _MiyukiFaceMicroDetailWeights;
float4 _MiyukiFaceMicroDetailScale;
half _MiyukiLookDevRimScale;

inline void GetMiyukiMicroDetailScale(out half creaseStr, out half tearStr, out half blushStr)
{
    if (_MiyukiFaceMicroDetailScale.w > 0.5)
    {
        creaseStr = clamp((half)_MiyukiFaceMicroDetailScale.x, 0.0h, 1.5h);
        tearStr = clamp((half)_MiyukiFaceMicroDetailScale.y, 0.0h, 1.5h);
        blushStr = clamp((half)_MiyukiFaceMicroDetailScale.z, 0.0h, 1.5h);
    }
    else
    {
        creaseStr = 0.45h;
        tearStr = 0.35h;
        blushStr = 0.25h;
    }
}

inline half GetMiyukiLookDevRimScale()
{
    return (_MiyukiFaceMicroDetailScale.w > 0.5) ? clamp(_MiyukiLookDevRimScale, 0.0h, 2.0h) : 1.0h;
}

inline float EvaluateWrapDiffuse(float ndotl, float wrapFactor)
{
    // Normalized energy-conserving Valve/Jimenez wrap diffuse (hits 1.0 at ndotl = 1.0)
    float w = clamp(wrapFactor, 0.0, 0.9);
    return saturate((ndotl + w) / (1.0 + w));
}

inline half3 EvaluatePreIntegratedSkinDiffuse(
    float rawNdotL,
    half3 sssColor,
    half sssStrength,
    half shadowAtten)
{
    // Separate R/G/B wrap factors let warm red scatter deeper across the terminator without muddying G/B
    float wrapR = saturate((rawNdotL + 0.48) / 1.48);
    float wrapG = saturate((rawNdotL + 0.30) / 1.30);
    float wrapB = saturate((rawNdotL + 0.22) / 1.22);
    half3 rgbWrap = half3((half)wrapR, (half)wrapG, (half)wrapB);

    float termT = (rawNdotL - 0.08) / 0.38;
    float terminatorCurve = exp(-(termT * termT));
    float backScatter = saturate((-rawNdotL + 0.25) * 0.55) * 0.30;
    half3 cleanSssTint = lerp(half3(1.0h, 0.62h, 0.56h), sssColor, 0.55h);
    half3 sssGlow = cleanSssTint * (half)((terminatorCurve * 0.42 + backScatter) * sssStrength * lerp(0.55, 1.0, (float)shadowAtten));
    return rgbWrap * shadowAtten + sssGlow;
}

inline half3 EvaluateSkinSssTerminator(
    float rawNdotL,
    half3 sssColor,
    half sssStrength,
    half shadowAtten)
{
    float termT = (rawNdotL - 0.06) / 0.34;
    float terminatorCurve = exp(-(termT * termT));
    float backScatter = saturate((-rawNdotL + 0.25) * 0.55) * 0.32;
    float sssWeight = (terminatorCurve * 0.55 + backScatter) * lerp(0.50, 1.0, (float)shadowAtten);
    return lerp(half3(1.0h, 0.62h, 0.56h), sssColor, 0.60h) * (sssStrength * (half)sssWeight);
}

inline half3 EvaluateCalibratedPbrIrradiance(float3 N)
{
    half3 sh = SampleSH(N);
    half3 sky = _MiyukiPbrSkyIrradiance.w > 0.5 ? (half3)_MiyukiPbrSkyIrradiance.xyz : half3(0.58h, 0.60h, 0.68h);
    half3 eq = _MiyukiPbrSkyIrradiance.w > 0.5 ? (half3)_MiyukiPbrEquatorIrradiance.xyz : half3(0.54h, 0.53h, 0.56h);
    half3 grd = _MiyukiPbrSkyIrradiance.w > 0.5 ? (half3)_MiyukiPbrGroundIrradiance.xyz : half3(0.42h, 0.40h, 0.44h);

    half upW = saturate((half)N.y);
    half downW = saturate((half)(-N.y));
    half3 hemi = lerp(eq, sky, upW);
    hemi = lerp(hemi, grd, downW);
    return max(sh, hemi);
}

inline half SampleMiyukiSsao(float2 normalizedScreenSpaceUV, half strength)
{
    #if defined(_SCREEN_SPACE_OCCLUSION)
        AmbientOcclusionFactor aoFactor = GetScreenSpaceAmbientOcclusion(normalizedScreenSpaceUV);
        return lerp(1.0h, aoFactor.indirectAmbientOcclusion, strength);
    #else
        return 1.0h;
    #endif
}

inline half3 EvaluatePbrIbl(
    float3 N,
    float3 V,
    float3 positionWS,
    float2 normalizedScreenSpaceUV,
    half3 albedo,
    half metallic,
    float roughness,
    half occlusion,
    half iblIntensity)
{
    float ndotv = saturate(dot(N, V));
    float3 F0 = lerp(float3(0.04, 0.04, 0.04), (float3)albedo, metallic);
    float3 F = MiyukiFresnelSchlickRoughness(F0, ndotv, roughness);
    float3 kD = (1.0 - F) * (1.0 - metallic);

    half3 irradiance = EvaluateCalibratedPbrIrradiance(N) + EvaluateMiyukiPbrLumenBounce(positionWS, N, normalizedScreenSpaceUV, 1.0h);
    half3 diffuseIbl = (half3)kD * albedo * irradiance * occlusion;

    float3 R = reflect(-V, N);
    half3 envSpec = GlossyEnvironmentReflection((half3)R, positionWS, (half)roughness, occlusion, normalizedScreenSpaceUV);
    half3 specIbl = envSpec * (half3)F;

    return (diffuseIbl + specIbl) * iblIntensity;
}

inline Light GetMiyukiMainLight(float3 positionWS)
{
    #if defined(_MAIN_LIGHT_SHADOWS) || defined(_MAIN_LIGHT_SHADOWS_CASCADE) || defined(_MAIN_LIGHT_SHADOWS_SCREEN)
        float4 shadowCoord = TransformWorldToShadowCoord(positionWS);
        return GetMainLight(shadowCoord);
    #else
        return GetMainLight();
    #endif
}

#endif
