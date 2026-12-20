Shader "JoyfulPascal/CrystalHoloStageFloor"
{
    Properties
    {
        _FloorBaseColor ("Floor Base Color", Color) = (0.022, 0.036, 0.088, 0.94)
        _SpotlightColor ("Center Pool Color", Color) = (0.095, 0.245, 0.460, 0.58)
        _MagicCyanColor ("Magic Circle Cyan", Color) = (0.360, 0.910, 1.000, 0.95)
        _MagicVioletColor ("Magic Circle Violet", Color) = (0.620, 0.480, 1.000, 0.85)
        _MaxRadius ("Stage Radius (m)", Range(1.2, 6.0)) = 3.15
        _BeatPulse ("Beat Pulse", Range(0.0, 1.5)) = 0.0
        _ContactShadowStrength ("Contact Shadow Strength", Range(0.0, 0.9)) = 0.55
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-10"
            "RenderPipeline" = "UniversalPipeline"
        }

        Pass
        {
            Name "CrystalHoloStageFloor"
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _FloorBaseColor;
                half4 _SpotlightColor;
                half4 _MagicCyanColor;
                half4 _MagicVioletColor;
                float _MaxRadius;
                float _BeatPulse;
                half _ContactShadowStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 posWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionWS = posWS;
                output.positionHCS = TransformWorldToHClip(posWS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 xz = input.positionWS.xz;
                float r = length(xz);
                float radialMask = 1.0 - smoothstep(_MaxRadius * 0.48, _MaxRadius, r);
                if (radialMask <= 0.001) discard;

                float t = _Time.y;
                float angle = (r > 1e-4) ? atan2(xz.y, xz.x) : 0.0;

                // Dark-glass reflective center gradient + subtle specular sheen
                float spot = exp(-(r * r) * 0.72);
                half3 baseCol = lerp(_FloorBaseColor.rgb, _SpotlightColor.rgb, (half)spot * _SpotlightColor.a);
                float gx = xz.x * 1.15;
                float glassReflection = exp(-(gx * gx)) * exp(-max(0.0, -xz.y) * 0.45) * 0.14;
                baseCol += _MagicCyanColor.rgb * (half)glassReflection;

                float rDeriv = max(fwidth(r), 0.0008);

                // Concentric magic circle rings
                float ringInner = 1.0 - saturate(abs(r - 0.58) / (rDeriv * 1.55));
                float ringMid = 1.0 - saturate(abs(r - 1.12) / (rDeriv * 1.85));
                float ringOuter = 1.0 - saturate(abs(r - 1.62) / (rDeriv * 1.85));
                float ringRim = 1.0 - saturate(abs(r - 2.15) / (rDeriv * 2.10));

                // 6-fold rotating crystalline snowflake arms & star polygon
                float rotA = angle + t * 0.14;
                float sector6 = abs(cos(rotA * 3.0));
                float hexStarRadius = 0.62 + 0.48 * pow(sector6, 2.2);
                float hexStarLine = (1.0 - saturate(abs(r - hexStarRadius) / (rDeriv * 2.2))) * step(r, 1.25);

                float rotB = angle - t * 0.10;
                float spoke6 = pow(abs(cos(rotB * 3.0)), 36.0) * smoothstep(0.22, 0.34, r) * (1.0 - smoothstep(1.50, 1.66, r));
                float branchTicks = pow(abs(cos((rotB + 0.26) * 6.0)), 28.0) * smoothstep(0.75, 0.85, r) * (1.0 - smoothstep(1.08, 1.15, r));

                // Outer rotating rune tick ring
                float runeAngle = angle + t * 0.22;
                float runeTicks = step(0.45, cos(runeAngle * 24.0)) * (1.0 - saturate(abs(r - 1.48) / 0.032));

                float cyanMask = saturate(ringInner * 0.85 + ringOuter * 0.90 + spoke6 * 0.85 + hexStarLine * 0.95);
                float violetMask = saturate(ringMid * 0.80 + ringRim * 0.65 + branchTicks * 0.80 + runeTicks * 0.55);

                half pulseBoost = (half)(1.0 + _BeatPulse * 0.72);
                baseCol += _MagicCyanColor.rgb * ((half)cyanMask * _MagicCyanColor.a * pulseBoost);
                baseCol += _MagicVioletColor.rgb * ((half)violetMask * _MagicVioletColor.a * pulseBoost);

                // Subtle stage grid outside the magic circle
                float2 gridUv = xz / 0.42;
                float2 gridDeriv = max(fwidth(gridUv), float2(0.0005, 0.0005));
                float2 gridDist = abs(frac(gridUv - 0.5) - 0.5) / (gridDeriv * 1.1);
                float gridLine = (1.0 - min(min(gridDist.x, gridDist.y), 1.0)) * smoothstep(1.15, 1.85, r);
                baseCol = lerp(baseCol, _MagicCyanColor.rgb * 0.45h, (half)gridLine * 0.22h * (half)radialMask);

                // Grounded contact shadow beneath Miyuki's stance
                float footDist = length(xz * float2(1.15, 1.35));
                half contactShadow = exp(-(half)(footDist * footDist) * 12.0h) * _ContactShadowStrength;
                baseCol *= (1.0h - contactShadow);

                half glowAlpha = saturate(((half)cyanMask + (half)violetMask) * 0.42h);
                half alpha = saturate((_FloorBaseColor.a * 0.84h + glowAlpha) * (half)radialMask);
                return half4(baseCol, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
