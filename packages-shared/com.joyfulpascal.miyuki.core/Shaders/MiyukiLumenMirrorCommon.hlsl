#ifndef MIYUKI_LUMEN_MIRROR_COMMON_INCLUDED
#define MIYUKI_LUMEN_MIRROR_COMMON_INCLUDED

// Round 3 (#35 / F6): Hybrid L2 SH3 Irradiance Probe-Grid + Half-Res Compute SSGI-Lite
// Shared across BOTH AnimeToon (routed through analytical 3-band cel quantizer with face proxy normal clamp)
// and SemiRealisticPBR (smooth diffuse indirect & contact bounce).

struct MiyukiSh3Probe
{
    float4 c0;
    float4 c1;
    float4 c2;
    float4 c3;
    float4 c4;
    float4 c5;
    float4 c6;
    float4 c7;
    float4 c8;
};

#if (SHADER_TARGET >= 45) && (defined(SHADER_API_METAL) || defined(SHADER_API_D3D11) || defined(SHADER_API_VULKAN) || defined(SHADER_API_GLCORE) || defined(SHADER_API_GLES3))
    StructuredBuffer<MiyukiSh3Probe> _MiyukiSh3ProbeBuffer;
    #define MIYUKI_HAS_SH3_PROBE_BUFFER 1
#endif

float4 _MiyukiSh3GridMin;       // xyz = world AABB min
float4 _MiyukiSh3GridInvSize;   // xyz = 1 / world AABB size
float4 _MiyukiSh3GridDims;      // xyz = (gx, gy, gz), w = totalProbes
float4 _MiyukiLumenMirrorConfig;// x = active01, y = pbrBounceWeight, z = animeCelBounceWeight, w = celBandSoftness

TEXTURE2D(_MiyukiSsgiBounceTex);
SAMPLER(sampler_MiyukiSsgiBounceTex);
half _MiyukiSsgiWeight;

inline half3 EvaluateSingleMiyukiSh3Probe(MiyukiSh3Probe p, float3 n)
{
    float x = n.x;
    float y = n.y;
    float z = n.z;

    float b0 = 0.28209479;
    float b1 = 0.48860251 * y;
    float b2 = 0.48860251 * z;
    float b3 = 0.48860251 * x;
    float b4 = 1.09254843 * x * y;
    float b5 = 1.09254843 * y * z;
    float b6 = 0.31539157 * (3.0 * z * z - 1.0);
    float b7 = 1.09254843 * x * z;
    float b8 = 0.54627422 * (x * x - y * y);

    float3 rad =
        p.c0.rgb * b0 +
        p.c1.rgb * b1 +
        p.c2.rgb * b2 +
        p.c3.rgb * b3 +
        p.c4.rgb * b4 +
        p.c5.rgb * b5 +
        p.c6.rgb * b6 +
        p.c7.rgb * b7 +
        p.c8.rgb * b8;
    return max((half3)rad, half3(0.0h, 0.0h, 0.0h));
}

inline half3 EvaluateMiyukiSh3ProbeGrid(float3 posWS, float3 normalWS)
{
    #if defined(MIYUKI_HAS_SH3_PROBE_BUFFER)
    if (_MiyukiLumenMirrorConfig.x < 0.5 || _MiyukiSh3GridDims.w < 0.5)
    {
        return half3(0.0h, 0.0h, 0.0h);
    }

    int gx = max(1, (int)(_MiyukiSh3GridDims.x + 0.5));
    int gy = max(1, (int)(_MiyukiSh3GridDims.y + 0.5));
    int gz = max(1, (int)(_MiyukiSh3GridDims.z + 0.5));

    float3 uvw = saturate((posWS - _MiyukiSh3GridMin.xyz) * _MiyukiSh3GridInvSize.xyz);
    float3 fCoord = uvw * float3((float)(gx - 1), (float)(gy - 1), (float)(gz - 1));

    int x0 = clamp((int)floor(fCoord.x), 0, gx - 1);
    int y0 = clamp((int)floor(fCoord.y), 0, gy - 1);
    int z0 = clamp((int)floor(fCoord.z), 0, gz - 1);
    int x1 = min(x0 + 1, gx - 1);
    int y1 = min(y0 + 1, gy - 1);
    int z1 = min(z0 + 1, gz - 1);

    float3 fracCoord = fCoord - float3((float)x0, (float)y0, (float)z0);
    float3 N = SafeNormalize(normalWS);

    int strideZ = gx * gy;
    half3 c000 = EvaluateSingleMiyukiSh3Probe(_MiyukiSh3ProbeBuffer[z0 * strideZ + y0 * gx + x0], N);
    half3 c100 = EvaluateSingleMiyukiSh3Probe(_MiyukiSh3ProbeBuffer[z0 * strideZ + y0 * gx + x1], N);
    half3 c010 = EvaluateSingleMiyukiSh3Probe(_MiyukiSh3ProbeBuffer[z0 * strideZ + y1 * gx + x0], N);
    half3 c110 = EvaluateSingleMiyukiSh3Probe(_MiyukiSh3ProbeBuffer[z0 * strideZ + y1 * gx + x1], N);
    half3 c001 = EvaluateSingleMiyukiSh3Probe(_MiyukiSh3ProbeBuffer[z1 * strideZ + y0 * gx + x0], N);
    half3 c101 = EvaluateSingleMiyukiSh3Probe(_MiyukiSh3ProbeBuffer[z1 * strideZ + y0 * gx + x1], N);
    half3 c011 = EvaluateSingleMiyukiSh3Probe(_MiyukiSh3ProbeBuffer[z1 * strideZ + y1 * gx + x0], N);
    half3 c111 = EvaluateSingleMiyukiSh3Probe(_MiyukiSh3ProbeBuffer[z1 * strideZ + y1 * gx + x1], N);

    half3 c00 = lerp(c000, c100, (half)fracCoord.x);
    half3 c10 = lerp(c010, c110, (half)fracCoord.x);
    half3 c01 = lerp(c001, c101, (half)fracCoord.x);
    half3 c11 = lerp(c011, c111, (half)fracCoord.x);
    half3 c0 = lerp(c00, c10, (half)fracCoord.y);
    half3 c1 = lerp(c01, c11, (half)fracCoord.y);
    return lerp(c0, c1, (half)fracCoord.z);
    #else
    return half3(0.0h, 0.0h, 0.0h);
    #endif
}

inline half3 SampleMiyukiSsgiBounce(float2 screenUV)
{
    if (_MiyukiLumenMirrorConfig.x < 0.5 || _MiyukiSsgiWeight <= 0.001h)
    {
        return half3(0.0h, 0.0h, 0.0h);
    }
    half3 bounce = SAMPLE_TEXTURE2D_LOD(_MiyukiSsgiBounceTex, sampler_MiyukiSsgiBounceTex, saturate(screenUV), 0).rgb;
    return min(max(bounce, half3(0.0h, 0.0h, 0.0h)) * _MiyukiSsgiWeight, half3(0.85h, 0.85h, 0.85h));
}

// Analytical 3-band Anime cel radiance quantizer matching f6_lumen_mirror_light_vectors.json
inline half3 QuantizeAnimeCelRadiance3Band(half3 linearRadiance, half bandSoftness)
{
    half3 safeRad = max(linearRadiance, half3(0.0h, 0.0h, 0.0h));
    half luma = dot(safeRad, half3(0.2126h, 0.7152h, 0.0722h));
    if (luma <= 1e-5h)
    {
        return half3(0.0h, 0.0h, 0.0h);
    }
    half s = clamp(bandSoftness, 0.01h, 0.25h);
    half t1 = smoothstep(0.18h - s, 0.18h + s, luma);
    half t2 = smoothstep(0.54h - s, 0.54h + s, luma);
    half qLuma = (0.10h + (0.36h - 0.10h) * t1) + (0.72h - 0.36h) * t2;
    half scale = qLuma / luma;
    return min(safeRad * scale, half3(1.15h, 1.15h, 1.15h));
}

// Unified AnimeToon cel-quantized Lumen Mirror bounce (call with proxyN on faces!)
inline half3 EvaluateMiyukiAnimeLumenBounce(float3 posWS, float3 safeNormalWS, float2 screenUV)
{
    if (_MiyukiLumenMirrorConfig.x < 0.5 || _MiyukiLumenMirrorConfig.z <= 0.001)
    {
        return half3(0.0h, 0.0h, 0.0h);
    }
    half3 rawField = EvaluateMiyukiSh3ProbeGrid(posWS, safeNormalWS) + SampleMiyukiSsgiBounce(screenUV) * 0.65h;
    half3 celField = QuantizeAnimeCelRadiance3Band(rawField, (half)_MiyukiLumenMirrorConfig.w);
    return min(celField * (half)_MiyukiLumenMirrorConfig.z, half3(0.42h, 0.40h, 0.42h));
}

// Unified SemiRealisticPBR smooth indirect & contact bounce
inline half3 EvaluateMiyukiPbrLumenBounce(float3 posWS, float3 normalWS, float2 screenUV, half occlusion)
{
    if (_MiyukiLumenMirrorConfig.x < 0.5 || _MiyukiLumenMirrorConfig.y <= 0.001)
    {
        return half3(0.0h, 0.0h, 0.0h);
    }
    half3 sh3 = EvaluateMiyukiSh3ProbeGrid(posWS, normalWS);
    half3 ssgi = SampleMiyukiSsgiBounce(screenUV);
    return min((sh3 + ssgi) * ((half)_MiyukiLumenMirrorConfig.y * occlusion), half3(0.75h, 0.75h, 0.75h));
}

#endif
