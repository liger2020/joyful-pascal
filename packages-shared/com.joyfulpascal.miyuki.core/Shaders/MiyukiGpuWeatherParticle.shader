Shader "Miyuki/GpuWeatherParticle"
{
    Properties
    {
        _WeatherAtlas ("Weather SDF Atlas", 2D) = "white" {}
        _GlobalOpacity ("Global Opacity", Range(0, 2)) = 1.0
        _InvSoftFadeMeters ("Soft Depth Fade Inv Meters", Range(0.5, 20.0)) = 4.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+5"
            "IgnoreProjector" = "True"
        }

        Cull Off
        ZWrite Off
        ZTest LEqual
        // Premultiplied alpha: alpha-blended petals output (rgb*a, a); additive sparks output (rgb*a, 0).
        // Zero One keeps destination alpha untouched (100% alpha-safe for RGBA/Overlay captures).
        Blend One OneMinusSrcAlpha, Zero One

        Pass
        {
            Name "MiyukiGpuWeatherForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma exclude_renderers gles
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            struct GpuWeatherParticle
            {
                float3 position;
                float age;
                float3 velocity;
                float lifetime;
                float4 color;
                float size;
                float rotation;
                float spinSpeed;
                uint flags;
            };

            StructuredBuffer<GpuWeatherParticle> _Particles;

            TEXTURE2D(_WeatherAtlas);
            SAMPLER(sampler_WeatherAtlas);

            CBUFFER_START(UnityPerMaterial)
                float _GlobalOpacity;
                float _InvSoftFadeMeters;
                float4x4 _WeatherLocalToWorld;
            CBUFFER_END

            struct Attributes
            {
                uint vertexID : SV_VertexID;
                uint instanceID : SV_InstanceID;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 localUv : TEXCOORD0;
                float4 color : COLOR0;
                nointerpolation uint flags : TEXCOORD1;
                float lifeNorm : TEXCOORD2;
                float eyeDepth : TEXCOORD3;
            };

            static const float2 kQuadCorners[4] =
            {
                float2(-1.0, -1.0),
                float2( 1.0, -1.0),
                float2( 1.0,  1.0),
                float2(-1.0,  1.0)
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                GpuWeatherParticle p = _Particles[input.instanceID];

                float lifeT = saturate(p.age / max(p.lifetime, 0.001));
                float fadeIn = saturate(lifeT * 6.5);
                float fadeOut = saturate((1.0 - lifeT) * 4.0);
                float envAlpha = fadeIn * fadeOut * p.color.a * _GlobalOpacity;

                if (envAlpha < 0.004)
                {
                    o.positionCS = float4(2.0, 2.0, 2.0, 1.0);
                    o.localUv = 0.0;
                    o.color = 0.0;
                    o.flags = 0u;
                    o.lifeNorm = 0.0;
                    o.eyeDepth = 0.0;
                    return o;
                }

                float3 centerWS = mul(_WeatherLocalToWorld, float4(p.position, 1.0)).xyz;
                float3 centerVS = TransformWorldToView(centerWS);
                if (centerVS.z > -0.05)
                {
                    o.positionCS = float4(2.0, 2.0, 2.0, 1.0);
                    o.localUv = 0.0;
                    o.color = 0.0;
                    o.flags = 0u;
                    o.lifeNorm = 0.0;
                    o.eyeDepth = 0.0;
                    return o;
                }

                uint kind = p.flags & 0xFu;
                bool stretchVel = (p.flags & 16u) != 0u;
                float2 corner = kQuadCorners[input.vertexID & 3u];
                float3 camRight = float3(UNITY_MATRIX_V[0].x, UNITY_MATRIX_V[0].y, UNITY_MATRIX_V[0].z);
                float3 camUp = float3(UNITY_MATRIX_V[1].x, UNITY_MATRIX_V[1].y, UNITY_MATRIX_V[1].z);

                float3 worldPos;
                if (kind == 5u)
                {
                    // Flat horizontal expanding ground splash ring
                    float ringScale = p.size * lerp(0.35, 1.85, lifeT);
                    worldPos = centerWS + float3(corner.x * ringScale, 0.0, corner.y * ringScale);
                }
                else if (stretchVel)
                {
                    float3 velWS = mul((float3x3)_WeatherLocalToWorld, p.velocity);
                    float speed = length(velWS);
                    float3 dirWS = speed > 0.001 ? (velWS / speed) : float3(0.0, -1.0, 0.0);
                    float3 viewDir = normalize(_WorldSpaceCameraPos - centerWS);
                    float3 side = cross(dirWS, viewDir);
                    float sideLen = length(side);
                    side = sideLen > 0.001 ? (side / sideLen) : camRight;

                    float stretchFactor = (kind == 2u && speed > 1.6) ? clamp(speed * 2.1, 3.2, 7.5) : 3.5;
                    float halfW = p.size * 0.55;
                    float halfL = p.size * stretchFactor;
                    worldPos = centerWS + side * (corner.x * halfW) + dirWS * (corner.y * halfL);
                }
                else
                {
                    float c = cos(p.rotation);
                    float s = sin(p.rotation);
                    float2 rotCorner = float2(corner.x * c - corner.y * s, corner.x * s + corner.y * c);
                    // Subtle 3D flutter foreshortening for cherry blossom petals
                    float flutter = (kind == 0u) ? (0.55 + 0.45 * abs(cos(p.rotation * 1.7 + p.age * 2.4))) : 1.0;
                    float radius = p.size * ((kind == 3u) ? lerp(1.15, 0.45, lifeT) : 1.0);
                    worldPos = centerWS + camRight * (rotCorner.x * radius) + camUp * (rotCorner.y * radius * flutter);
                }

                o.positionCS = TransformWorldToHClip(worldPos);
                o.localUv = corner;
                o.color = float4(p.color.rgb, envAlpha);
                o.flags = p.flags;
                o.lifeNorm = lifeT;
                o.eyeDepth = -centerVS.z;
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                uint kind = input.flags & 0xFu;
                bool isAdditive = (input.flags & 32u) != 0u;
                float2 qUv = input.localUv * 0.5 + 0.5;
                float alphaMask = 0.0;
                half3 tintCol = (half3)input.color.rgb;

                if (kind <= 3u)
                {
                    // Sample 2x2 procedural 512x512 SDF Weather Atlas
                    // 0=Top-Left (Sakura), 1=Top-Right (Snow), 2=Bottom-Left (Rain/Meteor), 3=Bottom-Right (Starburst)
                    float2 tileOffset = float2(
                        (kind == 1u || kind == 3u) ? 0.5 : 0.0,
                        (kind == 0u || kind == 1u) ? 0.5 : 0.0);
                    float2 atlasUv = tileOffset + saturate(qUv) * 0.5;
                    half4 tex = SAMPLE_TEXTURE2D(_WeatherAtlas, sampler_WeatherAtlas, atlasUv);
                    alphaMask = (float)tex.a;
                    tintCol *= tex.rgb;
                }
                else if (kind == 4u)
                {
                    // Soft circular bokeh / sunlit dust mote halo
                    float r = length(input.localUv);
                    clip(1.0 - r);
                    float disc = smoothstep(1.0, 0.35, r);
                    float rim = smoothstep(0.55, 0.85, r) * smoothstep(1.0, 0.82, r) * 0.28;
                    alphaMask = saturate(disc * 0.72 + rim);
                }
                else
                {
                    // Kind 5: expanding rain splash ring on balcony / window sill
                    float r = length(input.localUv);
                    clip(1.0 - r);
                    float ringRadius = lerp(0.18, 0.88, input.lifeNorm);
                    float ringDist = abs(r - ringRadius);
                    alphaMask = smoothstep(0.14, 0.02, ringDist) * (1.0 - input.lifeNorm);
                }

                float finalAlpha = saturate(alphaMask * input.color.a);
                clip(finalAlpha - 0.006);

                // Soft scene depth fade (URP 17.6 _CameraDepthTexture)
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
                    float depthDiff = sceneEyeZ - input.eyeDepth;
                    float softFade = saturate(depthDiff * _InvSoftFadeMeters);
                    finalAlpha *= softFade;
                    clip(finalAlpha - 0.004);
                }

                half3 premulRgb = tintCol * (half)finalAlpha;
                half outA = isAdditive ? 0.0h : (half)finalAlpha;
                return half4(premulRgb, outA);
            }
            ENDHLSL
        }
    }
}
