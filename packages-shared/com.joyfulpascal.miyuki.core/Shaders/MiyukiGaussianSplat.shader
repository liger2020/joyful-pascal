Shader "Miyuki/GaussianSplat"
{
    Properties
    {
        _Exposure ("Exposure", Range(0.1, 4.0)) = 1.0
        _SplatScale ("Splat Scale", Range(0.1, 3.0)) = 1.0
        _MoodTint ("Mood Tint", Color) = (1, 1, 1, 1)
        _DepthOcclusionEnabled ("Depth Occlusion Enabled", Range(0.0, 1.0)) = 1.0
        _DepthOcclusionSoftness ("Depth Occlusion Softness", Range(0.005, 0.5)) = 0.06
        [HideInInspector] _ZTestMode ("ZTest Mode", Float) = 4.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent-50"
            "IgnoreProjector" = "True"
        }

        Cull Off
        ZWrite Off
        ZTest [_ZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

        Pass
        {
            Name "GaussianSplatForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma exclude_renderers gles
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            struct SplatGpuData
            {
                float3 position;
                float opacity;
                float3 scale;
                float pad0;
                float4 rotation;
                float4 color;
            };

            struct SplatShL1Packed
            {
                uint w0;
                uint w1;
                uint w2;
                uint w3;
                uint w4;
            };

            struct SplatShL3Packed
            {
                uint w0;
                uint w1;
                uint w2;
                uint w3;
                uint w4;
                uint w5;
                uint w6;
                uint w7;
                uint w8;
                uint w9;
                uint w10;
                uint w11;
            };

            StructuredBuffer<SplatGpuData> _SplatBuffer;
            StructuredBuffer<SplatShL1Packed> _ShL1Buffer;
            StructuredBuffer<SplatShL3Packed> _ShL3Buffer;
            StructuredBuffer<uint> _SortIndices;

            CBUFFER_START(UnityPerMaterial)
                float _Exposure;
                float _SplatScale;
                half4 _MoodTint;
                float _DepthOcclusionEnabled;
                float _DepthOcclusionSoftness;
                float4x4 _SplatLocalToWorld;
                float4x4 _SplatWorldToLocal;
                float _HasShL1;
                float _HasShL3;
                float _ShDegree;
            CBUFFER_END

            struct Attributes
            {
                uint vertexID : SV_VertexID;
                uint instanceID : SV_InstanceID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 eyeDepthAndThickness : TEXCOORD1;
                half4 color : COLOR0;
            };

            static const float2 kQuadCorners[4] =
            {
                float2(-1.0, -1.0),
                float2( 1.0, -1.0),
                float2( 1.0,  1.0),
                float2(-1.0,  1.0)
            };

            float3 RotateByQuat(float4 q, float3 v)
            {
                float3 t = 2.0 * cross(q.xyz, v);
                return v + q.w * t + cross(q.xyz, t);
            }

            float UnpackShByteConst(uint word, uint shift)
            {
                return ((float)((word >> shift) & 0xFFu) - 128.0) / 127.0;
            }

            float3 UnpackShVec(uint wA, uint sA, uint wB, uint sB, uint wC, uint sC, float bandScale)
            {
                return float3(
                    UnpackShByteConst(wA, sA),
                    UnpackShByteConst(wB, sB),
                    UnpackShByteConst(wC, sC)) * bandScale;
            }

            float3 EvaluateShL3Delta(SplatShL3Packed sh, float3 d, float degree)
            {
                float x = d.x;
                float y = d.y;
                float z = d.z;
                float3 acc = float3(0.0, 0.0, 0.0);

                // Band 1 (3 terms: bytes 0..8 -> w0, w1, w2.r; scale byte 45 -> w11>>8)
                float s1 = ((float)((sh.w11 >> 8u) & 0xFFu) / 255.0) * 2.5;
                if (s1 > 1e-5)
                {
                    const float kC1 = 0.4886025119029199;
                    acc += (-kC1 * y) * UnpackShVec(sh.w0, 0u,  sh.w0, 8u,  sh.w0, 16u, s1);
                    acc += ( kC1 * z) * UnpackShVec(sh.w0, 24u, sh.w1, 0u,  sh.w1, 8u,  s1);
                    acc += (-kC1 * x) * UnpackShVec(sh.w1, 16u, sh.w1, 24u, sh.w2, 0u,  s1);
                }

                // Band 2 (5 terms: bytes 9..23 -> w2.gba, w3, w4, w5; scale byte 46 -> w11>>16)
                if (degree >= 1.5)
                {
                    float s2 = ((float)((sh.w11 >> 16u) & 0xFFu) / 255.0) * 2.5;
                    if (s2 > 1e-5)
                    {
                        float xx = x * x, yy = y * y, zz = z * z;
                        float xy = x * y, yz = y * z, xz = x * z;
                        acc += ( 1.0925484305920792 * xy) * UnpackShVec(sh.w2, 8u,  sh.w2, 16u, sh.w2, 24u, s2);
                        acc += (-1.0925484305920792 * yz) * UnpackShVec(sh.w3, 0u,  sh.w3, 8u,  sh.w3, 16u, s2);
                        acc += ( 0.31539156525252005 * (2.0 * zz - xx - yy)) * UnpackShVec(sh.w3, 24u, sh.w4, 0u,  sh.w4, 8u,  s2);
                        acc += (-1.0925484305920792 * xz) * UnpackShVec(sh.w4, 16u, sh.w4, 24u, sh.w5, 0u,  s2);
                        acc += ( 0.5462742152960396 * (xx - yy)) * UnpackShVec(sh.w5, 8u,  sh.w5, 16u, sh.w5, 24u, s2);
                    }
                }

                // Band 3 (7 terms: bytes 24..44 -> w6..w10, w11.r; scale byte 47 -> w11>>24)
                if (degree >= 2.5)
                {
                    float s3 = ((float)((sh.w11 >> 24u) & 0xFFu) / 255.0) * 2.5;
                    if (s3 > 1e-5)
                    {
                        float xx = x * x, yy = y * y, zz = z * z;
                        float xy = x * y;
                        acc += (-0.5900435899266435 * y * (3.0 * xx - yy)) * UnpackShVec(sh.w6, 0u,  sh.w6, 8u,  sh.w6, 16u, s3);
                        acc += ( 2.890611442640554 * (xy * z)) * UnpackShVec(sh.w6, 24u, sh.w7, 0u,  sh.w7, 8u,  s3);
                        acc += (-0.4570457994644658 * y * (4.0 * zz - xx - yy)) * UnpackShVec(sh.w7, 16u, sh.w7, 24u, sh.w8, 0u,  s3);
                        acc += ( 0.3731763325901154 * z * (2.0 * zz - 3.0 * xx - 3.0 * yy)) * UnpackShVec(sh.w8, 8u,  sh.w8, 16u, sh.w8, 24u, s3);
                        acc += (-0.4570457994644658 * x * (4.0 * zz - xx - yy)) * UnpackShVec(sh.w9, 0u,  sh.w9, 8u,  sh.w9, 16u, s3);
                        acc += ( 1.445305721320277 * z * (xx - yy)) * UnpackShVec(sh.w9, 24u, sh.w10, 0u, sh.w10, 8u,  s3);
                        acc += (-0.5900435899266435 * x * (xx - 3.0 * yy)) * UnpackShVec(sh.w10, 16u, sh.w10, 24u, sh.w11, 0u, s3);
                    }
                }

                return acc;
            }

            Varyings Vert(Attributes input)
            {
                Varyings o;
                uint sortedIdx = _SortIndices[input.instanceID];
                SplatGpuData s = _SplatBuffer[sortedIdx];

                half alphaScale = saturate((half)(s.opacity * (float)_MoodTint.a));
                if (alphaScale < 0.008h)
                {
                    o.positionCS = float4(2.0, 2.0, 2.0, 1.0);
                    o.uv = float2(0.0, 0.0);
                    o.eyeDepthAndThickness = float2(0.0, 0.05);
                    o.color = half4(0.0h, 0.0h, 0.0h, 0.0h);
                    return o;
                }

                float3 centerWS = mul(_SplatLocalToWorld, float4(s.position, 1.0)).xyz;
                float3 centerVS = TransformWorldToView(centerWS);
                if (centerVS.z > -0.02)
                {
                    o.positionCS = float4(2.0, 2.0, 2.0, 1.0);
                    o.uv = float2(0.0, 0.0);
                    o.eyeDepthAndThickness = float2(0.0, 0.05);
                    o.color = half4(0.0h, 0.0h, 0.0h, 0.0h);
                    return o;
                }

                float3 camRight = float3(UNITY_MATRIX_V[0].x, UNITY_MATRIX_V[0].y, UNITY_MATRIX_V[0].z);
                float3 camUp = float3(UNITY_MATRIX_V[1].x, UNITY_MATRIX_V[1].y, UNITY_MATRIX_V[1].z);
                float3 camFwd = -float3(UNITY_MATRIX_V[2].x, UNITY_MATRIX_V[2].y, UNITY_MATRIX_V[2].z);

                float3 scaled = max(s.scale * _SplatScale, float3(0.001, 0.001, 0.001));
                float3x3 localRotScale = (float3x3)_SplatLocalToWorld;
                float3 axW = mul(localRotScale, RotateByQuat(s.rotation, float3(scaled.x, 0.0, 0.0)));
                float3 ayW = mul(localRotScale, RotateByQuat(s.rotation, float3(0.0, scaled.y, 0.0)));
                float3 azW = mul(localRotScale, RotateByQuat(s.rotation, float3(0.0, 0.0, scaled.z)));

                float rx = dot(axW, camRight);
                float ry = dot(ayW, camRight);
                float rz = dot(azW, camRight);
                float ux = dot(axW, camUp);
                float uy = dot(ayW, camUp);
                float uz = dot(azW, camUp);
                float fx = dot(axW, camFwd);
                float fy = dot(ayW, camFwd);
                float fz = dot(azW, camFwd);

                float covXX = rx * rx + ry * ry + rz * rz;
                float covYY = ux * ux + uy * uy + uz * uz;
                float covXY = rx * ux + ry * uy + rz * uz;
                float halfThickness = clamp(sqrt(max(1e-6, fx * fx + fy * fy + fz * fz)) * 1.5, 0.015, 0.35);

                float mid = 0.5 * (covXX + covYY);
                float diff = 0.5 * (covXX - covYY);
                float anisoSq = diff * diff + covXY * covXY;
                float detTerm = sqrt(max(0.0, anisoSq));
                float lambda1 = max(mid + detTerm, 1e-6);
                float lambda2 = max(mid - detTerm, 1e-6);

                float2 majorAxis = float2(1.0, 0.0);
                if (anisoSq > 1e-12)
                {
                    float angle = 0.5 * atan2(2.0 * covXY, covXX - covYY);
                    majorAxis = float2(cos(angle), sin(angle));
                }
                float2 minorAxis = float2(-majorAxis.y, majorAxis.x);

                float r1 = clamp(sqrt(lambda1) * 2.0, 0.002, 4.0);
                float r2 = clamp(sqrt(lambda2) * 2.0, 0.002, 4.0);

                float2 corner = kQuadCorners[input.vertexID & 3u];
                float2 planeOffset = majorAxis * (corner.x * r1) + minorAxis * (corner.y * r2);
                float3 worldPos = centerWS + camRight * planeOffset.x + camUp * planeOffset.y;

                float3 splatColor = s.color.rgb;
                if (_HasShL3 > 0.5 && _ShDegree >= 0.5)
                {
                    float3 viewLS = mul((float3x3)_SplatWorldToLocal, centerWS - _WorldSpaceCameraPos);
                    float vLen = length(viewLS);
                    float3 d = vLen > 1e-5 ? (viewLS / vLen) : float3(0.0, 0.0, 1.0);
                    splatColor += EvaluateShL3Delta(_ShL3Buffer[sortedIdx], d, _ShDegree);
                }
                else if (_HasShL1 > 0.5)
                {
                    SplatShL1Packed sh = _ShL1Buffer[sortedIdx];
                    float3 c1 = float3(
                        f16tof32(sh.w0 & 0xFFFFu),
                        f16tof32(sh.w1 >> 16),
                        f16tof32(sh.w3 & 0xFFFFu));
                    float3 c2 = float3(
                        f16tof32(sh.w0 >> 16),
                        f16tof32(sh.w2 & 0xFFFFu),
                        f16tof32(sh.w3 >> 16));
                    float3 c3 = float3(
                        f16tof32(sh.w1 & 0xFFFFu),
                        f16tof32(sh.w2 >> 16),
                        f16tof32(sh.w4 & 0xFFFFu));
                    float3 viewLS = mul((float3x3)_SplatWorldToLocal, centerWS - _WorldSpaceCameraPos);
                    float vLen = length(viewLS);
                    float3 viewDir = vLen > 1e-5 ? (viewLS / vLen) : float3(0.0, 0.0, 1.0);
                    const float kShC1 = 0.4886025119029199;
                    splatColor += kShC1 * (-viewDir.y * c1 + viewDir.z * c2 - viewDir.x * c3);
                }
                splatColor = saturate(splatColor);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    splatColor = SRGBToLinear(splatColor);
                #endif

                o.positionCS = TransformWorldToHClip(worldPos);
                o.uv = corner;
                o.eyeDepthAndThickness = float2(-centerVS.z, halfThickness);
                o.color = half4((half3)(splatColor * (float3)_MoodTint.rgb * _Exposure), alphaScale);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float r2 = dot(input.uv, input.uv);
                clip(1.0 - r2);
                float gauss = exp(-r2 * 4.0);
                float alphaF = gauss * (float)input.color.a;
                clip(alphaF - 0.008);

                // Foreground opaque mesh depth occlusion via URP 17 _CameraDepthTexture (empty-sky & overlay safe)
                if (_DepthOcclusionEnabled > 0.5)
                {
                    float2 screenUv = GetNormalizedScreenSpaceUV(input.positionCS);
                    float rawSceneDepth = SampleSceneDepth(screenUv);
                    #if UNITY_REVERSED_Z
                        bool hasSceneDepth = rawSceneDepth > 0.0001;
                    #else
                        bool hasSceneDepth = rawSceneDepth < 0.9999;
                    #endif
                    if (hasSceneDepth)
                    {
                        float sceneEyeZ = LinearEyeDepth(rawSceneDepth, _ZBufferParams);
                        float splatEyeZ = input.eyeDepthAndThickness.x;
                        float softRange = max(_DepthOcclusionSoftness, input.eyeDepthAndThickness.y);
                        float depthDiff = sceneEyeZ - splatEyeZ;
                        float occlusionFade = smoothstep(0.0, softRange, depthDiff);
                        alphaF *= occlusionFade;
                        clip(alphaF - 0.006);
                    }
                }

                return half4(input.color.rgb, (half)alphaF);
            }
            ENDHLSL
        }
    }
}
