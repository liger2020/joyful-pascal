#ifndef MIYUKI_PBR_COMMON_INCLUDED
#define MIYUKI_PBR_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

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
    float3 T = normalize(tangentWS - N * dot(N, tangentWS));
    float3 B = normalize(bitangentWS - N * dot(N, bitangentWS));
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
    float3 H = normalize(L + V);
    float ndoth = saturate(dot(N, H));
    float vdoth = saturate(dot(V, H));

    float D = MiyukiDistributionGGX(ndoth, roughness);
    float G = MiyukiGeometrySmithGGX(ndotl, ndotv, roughness);
    float3 F = MiyukiFresnelSchlick(F0, vdoth);
    return (D * G * F) / max(1e-4, 4.0 * ndotv);
}

inline float EvaluateWrapDiffuse(float ndotl, float wrapFactor)
{
    float w = clamp(wrapFactor, 0.0, 0.9);
    return saturate((ndotl + w) / ((1.0 + w) * (1.0 + w)));
}

inline half3 EvaluateSkinSssTerminator(
    float rawNdotL,
    half3 sssColor,
    half sssStrength,
    half shadowAtten)
{
    // Peaks warmly across the shadow terminator and soft back-wrap without washing full lit zones
    float terminatorCurve = exp(-pow((rawNdotL - 0.06) / 0.34, 2.0));
    float backScatter = saturate((-rawNdotL + 0.25) * 0.65) * 0.45;
    float sssWeight = (terminatorCurve * 0.85 + backScatter) * lerp(0.40, 1.0, shadowAtten);
    return sssColor * (sssStrength * sssWeight);
}

inline half3 EvaluatePbrIbl(
    float3 N,
    float3 V,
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

    half3 irradiance = SampleSH(N);
    half3 diffuseIbl = (half3)kD * albedo * irradiance * occlusion;

    float3 R = reflect(-V, N);
    half3 envSpec = GlossyEnvironmentReflection(R, roughness, occlusion);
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
