Shader "JoyfulPascal/AnimeStudioStageFloor"
{
    Properties
    {
        _FloorBaseColor ("Floor Base Color", Color) = (0.042, 0.062, 0.112, 0.86)
        _SpotlightColor ("Center Spotlight Color", Color) = (0.155, 0.255, 0.410, 0.48)
        _GridColor ("Primary Grid & Ring Color", Color) = (0.431, 0.906, 0.718, 0.28)
        _SubGridColor ("Sub Grid Color", Color) = (0.220, 0.310, 0.450, 0.26)
        _GridCellSize ("Grid Cell Size (m)", Range(0.1, 1.0)) = 0.325
        _MaxRadius ("Radial Fade Radius (m)", Range(0.8, 5.0)) = 2.45
        _ContactShadowStrength ("Contact Shadow Strength", Range(0.0, 0.9)) = 0.56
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
            Name "StudioStageFloor"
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
                half4 _GridColor;
                half4 _SubGridColor;
                float _GridCellSize;
                float _MaxRadius;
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
                float radialMask = 1.0 - smoothstep(_MaxRadius * 0.38, _MaxRadius, r);
                if (radialMask <= 0.001) discard;

                // Subtle reflective center spotlight pool
                float spotFalloff = exp(-(r * r) * 1.45);
                half3 col = lerp(_FloorBaseColor.rgb, _SpotlightColor.rgb, (half)spotFalloff * _SpotlightColor.a);

                // Anti-aliased WebGL-parity stage grid lines
                float cell = max(0.05, _GridCellSize);
                float2 gridUv = xz / cell;
                float2 gridDeriv = max(fwidth(gridUv), float2(0.0005, 0.0005));
                float2 gridDist = abs(frac(gridUv - 0.5) - 0.5) / (gridDeriv * 1.05);
                float subLine = 1.0 - min(min(gridDist.x, gridDist.y), 1.0);

                // Subtle center axes (x=0, z=0) + refined studio rings
                float2 axisDist = abs(xz) / (max(fwidth(xz), float2(0.0005, 0.0005)) * 1.15);
                float axisLine = 1.0 - min(min(axisDist.x, axisDist.y), 1.0);

                float rDeriv = max(fwidth(r), 0.0005);
                float ring1 = 1.0 - saturate(abs(r - 0.65) / (rDeriv * 1.15));
                float ring2 = 1.0 - saturate(abs(r - 1.30) / (rDeriv * 1.15));
                float primaryMask = max(axisLine * 0.55, max(ring1 * 0.58, ring2 * 0.42));

                col = lerp(col, _SubGridColor.rgb, (half)subLine * _SubGridColor.a * (half)radialMask);
                col = lerp(col, _GridColor.rgb, (half)primaryMask * _GridColor.a * (half)radialMask);

                // Soft grounded contact shadow beneath Miyuki's stance
                float footDist = length(xz * float2(1.15, 1.45));
                half contactShadow = exp(-(half)(footDist * footDist) * 14.0h) * _ContactShadowStrength;
                col *= (1.0h - contactShadow);

                half alpha = saturate((_FloorBaseColor.a * 0.78h + (half)primaryMask * 0.20h + (half)spotFalloff * 0.16h) * (half)radialMask);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
