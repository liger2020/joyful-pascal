using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Non-destructive Dual-Style Shader Lab profile persisted in a dedicated sidecar JSON
    /// (lookdev_shader_lab.json) so locked DesktopSettings / CompanionSettings DTO field counts stay untouched.
    /// </summary>
    [Serializable]
    public sealed class LookDevShaderLabProfile
    {
        public string presetId = LookDevShaderLabPresetCatalog.PresetMiyukiCalibrated;
        public float sdfSoftness = 0.030f;
        public float coralSssStrength = 0.40f;
        public float pbrSkinSssStrength = 0.44f;
        public float rimIntensityScale = 1.00f;
        public float outlineWidthScale = 1.00f;
        public float hairAnisoStrength = 1.00f;
        public float microCreaseStrength = 0.45f;
        public float tearMeniscusBoost = 0.35f;
        public float blushBoost = 0.25f;
        public string lumenMirrorTier = "Auto";

        public LookDevShaderLabProfile Clone()
        {
            return new LookDevShaderLabProfile
            {
                presetId = presetId,
                sdfSoftness = sdfSoftness,
                coralSssStrength = coralSssStrength,
                pbrSkinSssStrength = pbrSkinSssStrength,
                rimIntensityScale = rimIntensityScale,
                outlineWidthScale = outlineWidthScale,
                hairAnisoStrength = hairAnisoStrength,
                microCreaseStrength = microCreaseStrength,
                tearMeniscusBoost = tearMeniscusBoost,
                blushBoost = blushBoost,
                lumenMirrorTier = lumenMirrorTier
            };
        }
    }

    public static class LookDevShaderLabPresetCatalog
    {
        public const string PresetMiyukiCalibrated = "MiyukiCalibrated";
        public const string PresetCelCrisp = "CelCrisp";
        public const string PresetPorcelainEditorial = "PorcelainEditorial";
        public const string PresetWarmGolden = "WarmGolden";
        public const string PresetMidnightNeon = "MidnightNeon";
        public const string PresetCustom = "Custom";

        public const float MinSdfSoftness = 0.005f;
        public const float MaxSdfSoftness = 0.12f;
        public const float MinCoralSssStrength = 0.0f;
        public const float MaxCoralSssStrength = 1.0f;
        public const float MinPbrSkinSssStrength = 0.0f;
        public const float MaxPbrSkinSssStrength = 1.0f;
        public const float MinRimIntensityScale = 0.0f;
        public const float MaxRimIntensityScale = 2.0f;
        public const float MinOutlineWidthScale = 0.0f;
        public const float MaxOutlineWidthScale = 2.0f;
        public const float MinHairAnisoStrength = 0.0f;
        public const float MaxHairAnisoStrength = 2.0f;
        public const float MinMicroCreaseStrength = 0.0f;
        public const float MaxMicroCreaseStrength = 1.5f;
        public const float MinTearMeniscusBoost = 0.0f;
        public const float MaxTearMeniscusBoost = 1.5f;
        public const float MinBlushBoost = 0.0f;
        public const float MaxBlushBoost = 1.5f;

        public static readonly string[] OrderedPresetIds =
        {
            PresetMiyukiCalibrated,
            PresetCelCrisp,
            PresetPorcelainEditorial,
            PresetWarmGolden,
            PresetMidnightNeon
        };

        public static LookDevShaderLabProfile CreateCalibratedDefault()
        {
            return new LookDevShaderLabProfile
            {
                presetId = PresetMiyukiCalibrated,
                sdfSoftness = 0.030f,
                coralSssStrength = 0.40f,
                pbrSkinSssStrength = 0.44f,
                rimIntensityScale = 1.00f,
                outlineWidthScale = 1.00f,
                hairAnisoStrength = 1.00f,
                microCreaseStrength = 0.45f,
                tearMeniscusBoost = 0.35f,
                blushBoost = 0.25f,
                lumenMirrorTier = "Auto"
            };
        }

        public static LookDevShaderLabProfile CreatePreset(string presetId)
        {
            if (string.Equals(presetId, PresetCelCrisp, StringComparison.OrdinalIgnoreCase))
            {
                return new LookDevShaderLabProfile
                {
                    presetId = PresetCelCrisp,
                    sdfSoftness = 0.012f,
                    coralSssStrength = 0.26f,
                    pbrSkinSssStrength = 0.32f,
                    rimIntensityScale = 1.18f,
                    outlineWidthScale = 1.25f,
                    hairAnisoStrength = 1.15f,
                    microCreaseStrength = 0.35f,
                    tearMeniscusBoost = 0.40f,
                    blushBoost = 0.28f,
                    lumenMirrorTier = "Auto"
                };
            }
            if (string.Equals(presetId, PresetPorcelainEditorial, StringComparison.OrdinalIgnoreCase))
            {
                return new LookDevShaderLabProfile
                {
                    presetId = PresetPorcelainEditorial,
                    sdfSoftness = 0.055f,
                    coralSssStrength = 0.56f,
                    pbrSkinSssStrength = 0.62f,
                    rimIntensityScale = 0.92f,
                    outlineWidthScale = 0.78f,
                    hairAnisoStrength = 1.32f,
                    microCreaseStrength = 0.55f,
                    tearMeniscusBoost = 0.52f,
                    blushBoost = 0.34f,
                    lumenMirrorTier = "Auto"
                };
            }
            if (string.Equals(presetId, PresetWarmGolden, StringComparison.OrdinalIgnoreCase))
            {
                return new LookDevShaderLabProfile
                {
                    presetId = PresetWarmGolden,
                    sdfSoftness = 0.044f,
                    coralSssStrength = 0.68f,
                    pbrSkinSssStrength = 0.58f,
                    rimIntensityScale = 1.28f,
                    outlineWidthScale = 0.92f,
                    hairAnisoStrength = 1.22f,
                    microCreaseStrength = 0.48f,
                    tearMeniscusBoost = 0.44f,
                    blushBoost = 0.42f,
                    lumenMirrorTier = "Auto"
                };
            }
            if (string.Equals(presetId, PresetMidnightNeon, StringComparison.OrdinalIgnoreCase))
            {
                return new LookDevShaderLabProfile
                {
                    presetId = PresetMidnightNeon,
                    sdfSoftness = 0.022f,
                    coralSssStrength = 0.34f,
                    pbrSkinSssStrength = 0.48f,
                    rimIntensityScale = 1.62f,
                    outlineWidthScale = 1.12f,
                    hairAnisoStrength = 1.48f,
                    microCreaseStrength = 0.52f,
                    tearMeniscusBoost = 0.68f,
                    blushBoost = 0.30f,
                    lumenMirrorTier = "Auto"
                };
            }
            return CreateCalibratedDefault();
        }

        public static string NormalizePresetId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return PresetMiyukiCalibrated;
            string t = raw.Trim();
            for (int i = 0; i < OrderedPresetIds.Length; i++)
            {
                if (string.Equals(OrderedPresetIds[i], t, StringComparison.OrdinalIgnoreCase))
                {
                    return OrderedPresetIds[i];
                }
            }
            if (string.Equals(t, PresetCustom, StringComparison.OrdinalIgnoreCase))
            {
                return PresetCustom;
            }
            return PresetMiyukiCalibrated;
        }

        public static string NormalizeLumenTier(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Auto";
            string t = raw.Trim();
            if (string.Equals(t, "Ultra12Gb", StringComparison.OrdinalIgnoreCase)) return "Ultra12Gb";
            if (string.Equals(t, "Balanced8Gb", StringComparison.OrdinalIgnoreCase)) return "Balanced8Gb";
            if (string.Equals(t, "Compact6Gb", StringComparison.OrdinalIgnoreCase)) return "Compact6Gb";
            if (string.Equals(t, "EcoOff", StringComparison.OrdinalIgnoreCase)) return "EcoOff";
            return "Auto";
        }

        public static string GetDisplayLabel(string presetId)
        {
            string norm = NormalizePresetId(presetId);
            switch (norm)
            {
                case PresetCelCrisp: return "Cel Crisp";
                case PresetPorcelainEditorial: return "Porcelain Editorial";
                case PresetWarmGolden: return "Warm Golden";
                case PresetMidnightNeon: return "Midnight Neon";
                case PresetCustom: return "Custom";
                default: return "Miyuki Calibrated";
            }
        }

        public static LookDevShaderLabProfile Sanitize(LookDevShaderLabProfile input)
        {
            if (input == null) return CreateCalibratedDefault();
            var def = CreateCalibratedDefault();
            return new LookDevShaderLabProfile
            {
                presetId = NormalizePresetId(input.presetId),
                sdfSoftness = SafeClamp(input.sdfSoftness, MinSdfSoftness, MaxSdfSoftness, def.sdfSoftness),
                coralSssStrength = SafeClamp(input.coralSssStrength, MinCoralSssStrength, MaxCoralSssStrength, def.coralSssStrength),
                pbrSkinSssStrength = SafeClamp(input.pbrSkinSssStrength, MinPbrSkinSssStrength, MaxPbrSkinSssStrength, def.pbrSkinSssStrength),
                rimIntensityScale = SafeClamp(input.rimIntensityScale, MinRimIntensityScale, MaxRimIntensityScale, def.rimIntensityScale),
                outlineWidthScale = SafeClamp(input.outlineWidthScale, MinOutlineWidthScale, MaxOutlineWidthScale, def.outlineWidthScale),
                hairAnisoStrength = SafeClamp(input.hairAnisoStrength, MinHairAnisoStrength, MaxHairAnisoStrength, def.hairAnisoStrength),
                microCreaseStrength = SafeClamp(input.microCreaseStrength, MinMicroCreaseStrength, MaxMicroCreaseStrength, def.microCreaseStrength),
                tearMeniscusBoost = SafeClamp(input.tearMeniscusBoost, MinTearMeniscusBoost, MaxTearMeniscusBoost, def.tearMeniscusBoost),
                blushBoost = SafeClamp(input.blushBoost, MinBlushBoost, MaxBlushBoost, def.blushBoost),
                lumenMirrorTier = NormalizeLumenTier(input.lumenMirrorTier)
            };
        }

        public static bool IsCalibratedDefault(LookDevShaderLabProfile profile)
        {
            if (profile == null) return true;
            var def = CreateCalibratedDefault();
            return Mathf.Abs(profile.sdfSoftness - def.sdfSoftness) < 1e-4f &&
                   Mathf.Abs(profile.coralSssStrength - def.coralSssStrength) < 1e-4f &&
                   Mathf.Abs(profile.pbrSkinSssStrength - def.pbrSkinSssStrength) < 1e-4f &&
                   Mathf.Abs(profile.rimIntensityScale - def.rimIntensityScale) < 1e-4f &&
                   Mathf.Abs(profile.outlineWidthScale - def.outlineWidthScale) < 1e-4f &&
                   Mathf.Abs(profile.hairAnisoStrength - def.hairAnisoStrength) < 1e-4f &&
                   Mathf.Abs(profile.microCreaseStrength - def.microCreaseStrength) < 1e-4f &&
                   Mathf.Abs(profile.tearMeniscusBoost - def.tearMeniscusBoost) < 1e-4f &&
                   Mathf.Abs(profile.blushBoost - def.blushBoost) < 1e-4f;
        }

        private static float SafeClamp(float v, float min, float max, float fallback)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return fallback;
            return Mathf.Clamp(v, min, max);
        }
    }
}
