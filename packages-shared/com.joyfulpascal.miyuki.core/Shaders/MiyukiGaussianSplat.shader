Shader "Miyuki/GaussianSplat"
{
    Properties
    {
        _Exposure ("Exposure", Range(0.1, 4.0)) = 1.0
        _SplatScale ("Splat Scale", Range(0.1, 3.0)) = 1.0
        _MoodTint ("Mood Tint", Color) = (1, 1, 1, 1)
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
        ZTest LEqual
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

            StructuredBuffer<SplatGpuData> _SplatBuffer;
            StructuredBuffer<SplatShL1Packed> _ShL1Buffer;
            StructuredBuffer<uint> _SortIndices;

            CBUFFER_START(UnityPerMaterial)
                float _Exposure;
                float _SplatScale;
                half4 _MoodTint;
                float4x4 _SplatLocalToWorld;
                float _HasShL1;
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
                    o.color = half4(0.0h, 0.0h, 0.0h, 0.0h);
                    return o;
                }

                float3 centerWS = mul(_SplatLocalToWorld, float4(s.position, 1.0)).xyz;
                float3 centerVS = TransformWorldToView(centerWS);
                if (centerVS.z > -0.02)
                {
                    o.positionCS = float4(2.0, 2.0, 2.0, 1.0);
                    o.uv = float2(0.0, 0.0);
                    o.color = half4(0.0h, 0.0h, 0.0h, 0.0h);
                    return o;
                }

                float3 camRight = float3(UNITY_MATRIX_V[0].x, UNITY_MATRIX_V[0].y, UNITY_MATRIX_V[0].z);
                float3 camUp = float3(UNITY_MATRIX_V[1].x, UNITY_MATRIX_V[1].y, UNITY_MATRIX_V[1].z);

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

                float covXX = rx * rx + ry * ry + rz * rz;
                float covYY = ux * ux + uy * uy + uz * uz;
                float covXY = rx * ux + ry * uy + rz * uz;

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
                if (_HasShL1 > 0.5)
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
                    float3 viewDir = normalize(centerWS - _WorldSpaceCameraPos);
                    const float kShC1 = 0.4886025119029199;
                    splatColor += kShC1 * (-viewDir.y * c1 + viewDir.z * c2 - viewDir.x * c3);
                }
                splatColor = saturate(splatColor);
                #if !defined(UNITY_COLORSPACE_GAMMA)
                    splatColor = SRGBToLinear(splatColor);
                #endif

                o.positionCS = TransformWorldToHClip(worldPos);
                o.uv = corner;
                o.color = half4((half3)(splatColor * (float3)_MoodTint.rgb * _Exposure), alphaScale);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float r2 = dot(input.uv, input.uv);
                clip(1.0 - r2);
                float gauss = exp(-r2 * 4.0);
                half alpha = (half)(gauss * (float)input.color.a);
                clip(alpha - 0.008h);
                return half4(input.color.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
