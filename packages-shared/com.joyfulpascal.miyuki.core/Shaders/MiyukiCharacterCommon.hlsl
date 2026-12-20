#ifndef MIYUKI_CHARACTER_COMMON_INCLUDED
#define MIYUKI_CHARACTER_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

// Global character & lighting uniforms driven by MiyukiUnityBridge / MiyukiEnvironmentDirector
float3 _HeadForwardWS;
float3 _HeadRightWS;
float3 _HeadUpWS;
half4 _MiyukiRimColor;
half _MiyukiRimIntensity;
half4 _MiyukiFillColor;
float4 _MiyukiCharKeyDir;
half _EyeSparklePulse;
half2 _EyeMicroJiggle;
half _EyeDilation;
half _MiyukiWardrobeShimmerPulse;

inline float3 GetCharacterKeyDirection(float3 mainLightDirWS)
{
    if (_MiyukiCharKeyDir.w > 0.01 && dot(_MiyukiCharKeyDir.xyz, _MiyukiCharKeyDir.xyz) > 0.01)
    {
        return SafeNormalize(lerp(mainLightDirWS, SafeNormalize(_MiyukiCharKeyDir.xyz), saturate(_MiyukiCharKeyDir.w)));
    }
    return mainLightDirWS;
}

inline void GetCalibratedHeadBasis(out float3 headFwd, out float3 headRight, out float3 headUp)
{
    if (dot(_HeadForwardWS, _HeadForwardWS) > 0.01)
    {
        headFwd = normalize(_HeadForwardWS);
        headRight = normalize(_HeadRightWS);
        headUp = normalize(_HeadUpWS);
    }
    else
    {
        headFwd = float3(0.0, 0.0, 1.0);
        headRight = float3(1.0, 0.0, 0.0);
        headUp = float3(0.0, 1.0, 0.0);
    }
}

// Decodes weld-averaged tangent-space smooth normal from COLOR_0.rgb and width weight from COLOR_0.a
inline float3 DecodeSmoothOutlineNormalOS(float3 normalOS, float4 tangentOS, float4 color0, out float widthWeight)
{
    widthWeight = color0.a;
    // If vertex colors are unpopulated (e.g. default white), fall back to normalOS with full width
    float3 ts = color0.rgb * 2.0 - 1.0;
    float lenSq = dot(ts, ts);
    if (lenSq < 0.05)
    {
        return normalize(normalOS);
    }
    ts *= rsqrt(lenSq);
    float3 N = normalize(normalOS);
    float3 T = tangentOS.xyz;
    float tLenSq = dot(T, T);
    if (tLenSq < 0.001)
    {
        return N;
    }
    T = SafeNormalize(T - N * dot(N, T));
    float3 B = cross(N, T) * (tangentOS.w < 0.0 ? -1.0 : 1.0);
    float3 smoothOS = T * ts.x + B * ts.y + N * ts.z;
    return SafeNormalize(smoothOS);
}

inline float4 ComputeMiyukiOutlinePositionCS(
    float3 positionOS,
    float3 normalOS,
    float4 tangentOS,
    float4 color0,
    float baseWidth)
{
    float3 posWS = TransformObjectToWorld(positionOS);
    float weight = 1.0;
    float3 smoothNormalOS = DecodeSmoothOutlineNormalOS(normalOS, tangentOS, color0, weight);
    float effWidth = baseWidth * weight;
    if (effWidth <= 0.00001)
    {
        // Keep zero-extrusion surface vertex with positive clip W; fragOutline discards widthWeight <= 0.02
        return TransformWorldToHClip(posWS);
    }

    float3 normWS = TransformObjectToWorldNormal(smoothNormalOS);

    // Camera-distance + FOV scaling normalized to 1.0m at 60deg FOV so pixel thickness stays crisp across 0.55m-4.0m
    float invTanHalfFov = max(0.35, abs(unity_CameraProjection[1][1]));
    float camDist = distance(_WorldSpaceCameraPos, posWS);
    float distScale = clamp((camDist * 1.73205) / invTanHalfFov * 1.35, 0.48, 2.60);

    float3 extrudedWS = posWS + normWS * (effWidth * distScale);
    float4 posCS = TransformWorldToHClip(extrudedWS);

    // Subtle inner-line Z-offset bias away from camera so front surfaces win cleanly
    #if UNITY_REVERSED_Z
        posCS.z -= 0.00006 * posCS.w;
    #else
        posCS.z += 0.00006 * posCS.w;
    #endif
    return posCS;
}

// Screen-Space Depth-Rejected Silhouette Rim Light (replaces URP directional rimLight)
inline half3 EvaluateDepthRejectedSilhouetteRim(
    float4 positionHCS,
    float3 normalWS,
    float3 viewDirWS,
    float3 keyDirWS,
    half3 matRimColor,
    half rimPower,
    half rimLift,
    half pixelThickness)
{
    float2 screenUV = GetNormalizedScreenSpaceUV(positionHCS);
    float rawSelfDepth = SampleSceneDepth(screenUV);
    float selfEyeDepth = LinearEyeDepth(rawSelfDepth, _ZBufferParams);

    float3 normalVS = TransformWorldToViewDir(normalWS, true);
    float distFactor = clamp(1.35 / max(0.45, selfEyeDepth), 0.55, 1.45);
    float2 offsetUV = normalVS.xy * (pixelThickness * distFactor / max(float2(1.0, 1.0), _ScreenParams.xy));
    float2 sampleUV = clamp(screenUV + offsetUV, float2(0.001, 0.001), float2(0.999, 0.999));

    float rawNeighborDepth = SampleSceneDepth(sampleUV);
    float neighborEyeDepth = LinearEyeDepth(rawNeighborDepth, _ZBufferParams);

    // Reject interior seams; only illuminate true depth discontinuities (silhouettes)
    half depthDiff = saturate((neighborEyeDepth - selfEyeDepth - 0.035) * 8.0);
    half fresnel = pow(saturate(1.0h - saturate(dot(normalWS, viewDirWS)) + rimLift), max(1.0h, rimPower));
    half sideWeight = saturate(dot(normalWS, -keyDirWS) * 0.35h + 0.65h);

    half3 activeRim = (_MiyukiRimIntensity > 0.001h)
        ? (_MiyukiRimColor.rgb * _MiyukiRimIntensity)
        : matRimColor;

    return activeRim * (depthDiff * fresnel * sideWeight);
}

#endif
