using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Calibrated work-period look palettes and per-stage tri-band directional SH bounce tables
    /// with continuous 24-hour interpolation helpers for <see cref="MiyukiEnvironmentDirector"/>.
    /// </summary>
    public static class MiyukiEnvironmentPalettes
    {
        public static MiyukiEnvironmentDirector.EnvironmentLookState GetPaletteForPeriod(WorkPeriod period)
        {
            return period switch
            {
                WorkPeriod.Morning => new MiyukiEnvironmentDirector.EnvironmentLookState
                {
                    skyTopColor = new Color(0.32f, 0.66f, 0.98f, 1f),
                    skyHorizonColor = new Color(1.00f, 0.89f, 0.74f, 1f),
                    skySunMoonColor = new Color(1.00f, 0.95f, 0.78f, 1f),
                    skyBuildingTint = new Color(0.24f, 0.30f, 0.42f, 1f),
                    skyStarIntensity = 0.0f,
                    skyWindowLightScale = 0.04f,
                    keyColor = new Color(1.00f, 0.94f, 0.86f, 1f),
                    keyIntensity = 1.24f,
                    keyPosition = new Vector3(-1.05f, 2.25f, -2.15f),
                    fillColor = new Color(0.84f, 0.92f, 1.00f, 1f),
                    fillIntensity = 0.16f,
                    fillPosition = new Vector3(-1.6f, 1.5f, 2.0f),
                    rimColor = new Color(0.98f, 0.86f, 0.62f, 1f),
                    rimIntensity = 0.68f,
                    rimPosition = new Vector3(0f, 2.2f, -2.4f),
                    ambientSky = new Color(0.98f, 0.95f, 0.90f) * 0.20f,
                    ambientEquator = new Color(0.76f, 0.78f, 0.86f) * 0.18f,
                    ambientGround = new Color(0.32f, 0.34f, 0.40f) * 0.12f,
                    deskLampColor = new Color(1.00f, 0.84f, 0.58f, 1f),
                    deskLampIntensity = 0.08f,
                    mtoonGlobalRimTint = new Color(0.42f, 0.58f, 0.68f, 1f),
                    backdropRoomTint = new Color(1.04f, 0.98f, 0.92f, 1f),
                    backdropRoomExposure = 0.94f,
                    giWeights = new Vector3(1f, 0f, 0f),
                    splitToningShadows = new Color(0.45f, 0.49f, 0.56f, 1f),
                    splitToningHighlights = new Color(0.55f, 0.52f, 0.46f, 1f),
                    splitToningBalance = 6f
                },
                WorkPeriod.Noon => new MiyukiEnvironmentDirector.EnvironmentLookState
                {
                    skyTopColor = new Color(0.18f, 0.52f, 0.92f, 1f),
                    skyHorizonColor = new Color(0.76f, 0.91f, 1.00f, 1f),
                    skySunMoonColor = new Color(1.00f, 0.98f, 0.90f, 1f),
                    skyBuildingTint = new Color(0.24f, 0.31f, 0.44f, 1f),
                    skyStarIntensity = 0.0f,
                    skyWindowLightScale = 0.05f,
                    keyColor = new Color(1.00f, 0.985f, 0.945f, 1f),
                    keyIntensity = 0.90f,
                    keyPosition = new Vector3(-0.55f, 2.75f, -1.90f),
                    fillColor = new Color(0.86f, 0.94f, 1.00f, 1f),
                    fillIntensity = 0.32f,
                    fillPosition = new Vector3(-1.5f, 1.4f, 1.9f),
                    rimColor = new Color(0.58f, 0.90f, 0.98f, 1f),
                    rimIntensity = 0.62f,
                    rimPosition = new Vector3(0f, 2.2f, -2.4f),
                    ambientSky = Color.white * 0.38f,
                    ambientEquator = new Color(0.76f, 0.84f, 0.94f) * 0.34f,
                    ambientGround = new Color(0.34f, 0.38f, 0.46f) * 0.28f,
                    deskLampColor = new Color(1.00f, 0.90f, 0.72f, 1f),
                    deskLampIntensity = 0.04f,
                    mtoonGlobalRimTint = new Color(0.30f, 0.58f, 0.74f, 1f),
                    backdropRoomTint = new Color(1.05f, 1.02f, 0.98f, 1f),
                    backdropRoomExposure = 1.06f,
                    giWeights = new Vector3(1f, 0f, 0f),
                    splitToningShadows = new Color(0.47f, 0.50f, 0.54f, 1f),
                    splitToningHighlights = new Color(0.52f, 0.51f, 0.49f, 1f),
                    splitToningBalance = 0f
                },
                WorkPeriod.Sunset => new MiyukiEnvironmentDirector.EnvironmentLookState
                {
                    skyTopColor = new Color(0.22f, 0.16f, 0.44f, 1f),
                    skyHorizonColor = new Color(0.99f, 0.54f, 0.34f, 1f),
                    skySunMoonColor = new Color(1.00f, 0.76f, 0.42f, 1f),
                    skyBuildingTint = new Color(0.14f, 0.12f, 0.24f, 1f),
                    skyStarIntensity = 0.34f,
                    skyWindowLightScale = 0.72f,
                    keyColor = new Color(1.00f, 0.76f, 0.50f, 1f),
                    keyIntensity = 0.76f,
                    keyPosition = new Vector3(-1.25f, 1.55f, -2.15f),
                    fillColor = new Color(0.92f, 0.76f, 0.92f, 1f),
                    fillIntensity = 0.36f,
                    fillPosition = new Vector3(-1.6f, 1.4f, 1.9f),
                    rimColor = new Color(1.00f, 0.72f, 0.34f, 1f),
                    rimIntensity = 0.84f,
                    rimPosition = new Vector3(0f, 2.0f, -2.4f),
                    ambientSky = new Color(0.98f, 0.78f, 0.66f) * 0.42f,
                    ambientEquator = new Color(0.72f, 0.58f, 0.74f) * 0.38f,
                    ambientGround = new Color(0.28f, 0.26f, 0.36f) * 0.34f,
                    deskLampColor = new Color(1.00f, 0.76f, 0.42f, 1f),
                    deskLampIntensity = 0.36f,
                    mtoonGlobalRimTint = new Color(0.68f, 0.42f, 0.32f, 1f),
                    backdropRoomTint = new Color(1.06f, 0.88f, 0.76f, 1f),
                    backdropRoomExposure = 0.96f,
                    giWeights = new Vector3(0f, 1f, 0f),
                    splitToningShadows = new Color(0.48f, 0.45f, 0.56f, 1f),
                    splitToningHighlights = new Color(0.58f, 0.50f, 0.43f, 1f),
                    splitToningBalance = 12f
                },
                _ => new MiyukiEnvironmentDirector.EnvironmentLookState
                {
                    skyTopColor = new Color(0.06f, 0.09f, 0.20f, 1f),
                    skyHorizonColor = new Color(0.24f, 0.30f, 0.56f, 1f),
                    skySunMoonColor = new Color(0.98f, 0.96f, 0.86f, 1f),
                    skyBuildingTint = new Color(0.08f, 0.11f, 0.20f, 1f),
                    skyStarIntensity = 1.15f,
                    skyWindowLightScale = 1.0f,
                    keyColor = new Color(0.56f, 0.74f, 1.00f, 1f),
                    keyIntensity = 0.38f,
                    keyPosition = new Vector3(-0.95f, 2.20f, -2.25f),
                    fillColor = new Color(0.76f, 0.84f, 1.00f, 1f),
                    fillIntensity = 0.34f,
                    fillPosition = new Vector3(-1.6f, 1.5f, 2.0f),
                    rimColor = new Color(0.50f, 0.88f, 1.00f, 1f),
                    rimIntensity = 1.48f,
                    rimPosition = new Vector3(0f, 2.2f, -2.4f),
                    ambientSky = new Color(0.84f, 0.88f, 1.00f) * 0.38f,
                    ambientEquator = new Color(0.52f, 0.58f, 0.76f) * 0.34f,
                    ambientGround = new Color(0.22f, 0.26f, 0.34f) * 0.30f,
                    deskLampColor = new Color(1.00f, 0.78f, 0.44f, 1f),
                    deskLampIntensity = 0.52f,
                    mtoonGlobalRimTint = new Color(0.36f, 0.68f, 0.96f, 1f),
                    backdropRoomTint = new Color(0.92f, 0.95f, 1.02f, 1f),
                    backdropRoomExposure = 0.92f,
                    giWeights = new Vector3(0f, 0f, 1f),
                    splitToningShadows = new Color(0.43f, 0.47f, 0.57f, 1f),
                    splitToningHighlights = new Color(0.55f, 0.51f, 0.45f, 1f),
                    splitToningBalance = -10f
                }
            };
        }

        public static MiyukiEnvironmentDirector.EnvironmentLookState EvaluateLookForHour(float hour24)
        {
            float h = ((hour24 % 24f) + 24f) % 24f;
            var morning = GetPaletteForPeriod(WorkPeriod.Morning);
            var noon = GetPaletteForPeriod(WorkPeriod.Noon);
            var sunset = GetPaletteForPeriod(WorkPeriod.Sunset);
            var night = GetPaletteForPeriod(WorkPeriod.Night);

            if (h >= 5.0f && h < 6.5f) return MiyukiEnvironmentDirector.EnvironmentLookState.Lerp(night, morning, (h - 5.0f) / 1.5f);
            if (h >= 6.5f && h < 10.0f) return morning;
            if (h >= 10.0f && h < 11.5f) return MiyukiEnvironmentDirector.EnvironmentLookState.Lerp(morning, noon, (h - 10.0f) / 1.5f);
            if (h >= 11.5f && h < 16.0f) return noon;
            if (h >= 16.0f && h < 17.5f) return MiyukiEnvironmentDirector.EnvironmentLookState.Lerp(noon, sunset, (h - 16.0f) / 1.5f);
            if (h >= 17.5f && h < 19.0f) return sunset;
            if (h >= 19.0f && h < 20.5f) return MiyukiEnvironmentDirector.EnvironmentLookState.Lerp(sunset, night, (h - 19.0f) / 1.5f);
            return night;
        }

        /// <summary>
        /// Evaluates calibrated per-stage x per-WorkPeriod tri-band directional SH bounce
        /// (sky top, window horizon, warm floor bounce, harmonized character rim, and dominant bounce direction).
        /// Replaces overlapping-stage APV with zero-leak, zero-bloat stage transitions across Desktop, Studio, Overlay, and Mobile.
        /// </summary>
        public static MiyukiEnvironmentDirector.StageDirectionalBounceSh EvaluateStageDirectionalBounceSh(
            StudioBackdropPreset stage,
            WorkPeriod period,
            in MiyukiEnvironmentDirector.EnvironmentLookState baseState)
        {
            WorkPeriod concrete = period == WorkPeriod.Auto ? WorkPeriod.Night : period;
            Vector3 defaultDir = Vector3.Slerp(
                new Vector3(-0.46f, 0.44f, 0.77f).normalized,
                new Vector3(0.58f, 0.42f, 0.69f).normalized,
                Mathf.Clamp01(baseState.giWeights.z));

            Color sky = baseState.ambientSky;
            Color eq = baseState.ambientEquator;
            Color grd = baseState.ambientGround;
            Color rim = baseState.mtoonGlobalRimTint;
            Vector3 dir = defaultDir;

            switch (stage)
            {
                case StudioBackdropPreset.ModernLoft:
                    // Herringbone oak parquet + terracotta brick left wall + Venetian cream plaster + tall industrial window
                    switch (concrete)
                    {
                        case WorkPeriod.Morning:
                            sky = new Color(0.28f, 0.34f, 0.42f, 1f);
                            eq = new Color(0.27f, 0.25f, 0.24f, 1f);
                            grd = new Color(0.22f, 0.16f, 0.12f, 1f);
                            rim = new Color(0.56f, 0.66f, 0.74f, 1f);
                            dir = new Vector3(-0.52f, 0.48f, 0.71f).normalized;
                            break;
                        case WorkPeriod.Noon:
                            sky = new Color(0.42f, 0.46f, 0.52f, 1f);
                            eq = new Color(0.36f, 0.35f, 0.34f, 1f);
                            grd = new Color(0.28f, 0.22f, 0.17f, 1f);
                            rim = new Color(0.52f, 0.72f, 0.82f, 1f);
                            dir = new Vector3(-0.34f, 0.62f, 0.71f).normalized;
                            break;
                        case WorkPeriod.Sunset:
                            sky = new Color(0.44f, 0.30f, 0.34f, 1f);
                            eq = new Color(0.42f, 0.26f, 0.22f, 1f);
                            grd = new Color(0.30f, 0.17f, 0.13f, 1f);
                            rim = new Color(0.84f, 0.52f, 0.34f, 1f);
                            dir = new Vector3(-0.56f, 0.36f, 0.74f).normalized;
                            break;
                        default:
                            sky = new Color(0.24f, 0.28f, 0.40f, 1f);
                            eq = new Color(0.26f, 0.23f, 0.25f, 1f);
                            grd = new Color(0.22f, 0.16f, 0.13f, 1f);
                            rim = new Color(0.48f, 0.60f, 0.86f, 1f);
                            dir = new Vector3(0.48f, 0.46f, 0.75f).normalized;
                            break;
                    }
                    break;

                case StudioBackdropPreset.CafeWindow:
                    // Warm walnut floor + espresso wainscot + cream stucco + amber pendant lamps + European/Tokyo street window
                    switch (concrete)
                    {
                        case WorkPeriod.Morning:
                            sky = new Color(0.32f, 0.30f, 0.27f, 1f);
                            eq = new Color(0.30f, 0.27f, 0.22f, 1f);
                            grd = new Color(0.21f, 0.15f, 0.10f, 1f);
                            rim = new Color(0.76f, 0.68f, 0.48f, 1f);
                            dir = new Vector3(-0.42f, 0.42f, 0.80f).normalized;
                            break;
                        case WorkPeriod.Noon:
                            sky = new Color(0.44f, 0.42f, 0.38f, 1f);
                            eq = new Color(0.38f, 0.36f, 0.32f, 1f);
                            grd = new Color(0.26f, 0.20f, 0.14f, 1f);
                            rim = new Color(0.68f, 0.76f, 0.66f, 1f);
                            dir = new Vector3(-0.28f, 0.56f, 0.78f).normalized;
                            break;
                        case WorkPeriod.Sunset:
                            sky = new Color(0.48f, 0.33f, 0.26f, 1f);
                            eq = new Color(0.46f, 0.29f, 0.20f, 1f);
                            grd = new Color(0.32f, 0.19f, 0.11f, 1f);
                            rim = new Color(0.92f, 0.60f, 0.30f, 1f);
                            dir = new Vector3(-0.50f, 0.34f, 0.80f).normalized;
                            break;
                        default:
                            sky = new Color(0.28f, 0.23f, 0.24f, 1f);
                            eq = new Color(0.30f, 0.22f, 0.18f, 1f);
                            grd = new Color(0.25f, 0.16f, 0.10f, 1f);
                            rim = new Color(0.84f, 0.60f, 0.36f, 1f);
                            dir = new Vector3(0.34f, 0.48f, 0.81f).normalized;
                            break;
                    }
                    break;

                case StudioBackdropPreset.NightBalcony:
                    // Open panoramic sky + dark slate paver deck + warm cedar pergola + gold fairy lights & bay skyline
                    switch (concrete)
                    {
                        case WorkPeriod.Morning:
                            sky = new Color(0.28f, 0.38f, 0.50f, 1f);
                            eq = new Color(0.26f, 0.32f, 0.40f, 1f);
                            grd = new Color(0.14f, 0.16f, 0.21f, 1f);
                            rim = new Color(0.46f, 0.76f, 0.92f, 1f);
                            dir = new Vector3(-0.48f, 0.58f, 0.66f).normalized;
                            break;
                        case WorkPeriod.Noon:
                            sky = new Color(0.38f, 0.48f, 0.60f, 1f);
                            eq = new Color(0.34f, 0.42f, 0.50f, 1f);
                            grd = new Color(0.19f, 0.22f, 0.28f, 1f);
                            rim = new Color(0.56f, 0.84f, 0.96f, 1f);
                            dir = new Vector3(-0.30f, 0.68f, 0.67f).normalized;
                            break;
                        case WorkPeriod.Sunset:
                            sky = new Color(0.38f, 0.24f, 0.44f, 1f);
                            eq = new Color(0.44f, 0.26f, 0.34f, 1f);
                            grd = new Color(0.22f, 0.15f, 0.20f, 1f);
                            rim = new Color(0.90f, 0.54f, 0.48f, 1f);
                            dir = new Vector3(-0.54f, 0.38f, 0.75f).normalized;
                            break;
                        default:
                            sky = new Color(0.18f, 0.24f, 0.44f, 1f);
                            eq = new Color(0.20f, 0.24f, 0.40f, 1f);
                            grd = new Color(0.14f, 0.15f, 0.22f, 1f);
                            rim = new Color(0.44f, 0.74f, 1.00f, 1f);
                            dir = new Vector3(-0.36f, 0.56f, 0.75f).normalized;
                            break;
                    }
                    break;

                default:
                    // CozyStudyDesk: slate-indigo room + honey-oak desk + subtle warm practical desk-lamp bounce in Sunset/Night
                    switch (concrete)
                    {
                        case WorkPeriod.Morning:
                            sky = new Color(0.21f, 0.22f, 0.24f, 1f);
                            eq = new Color(0.16f, 0.17f, 0.20f, 1f);
                            grd = new Color(0.11f, 0.09f, 0.08f, 1f);
                            rim = new Color(0.44f, 0.60f, 0.70f, 1f);
                            dir = new Vector3(-0.44f, 0.45f, 0.78f).normalized;
                            break;
                        case WorkPeriod.Noon:
                            sky = new Color(0.37f, 0.39f, 0.42f, 1f);
                            eq = new Color(0.27f, 0.30f, 0.35f, 1f);
                            grd = new Color(0.15f, 0.14f, 0.14f, 1f);
                            rim = new Color(0.32f, 0.60f, 0.76f, 1f);
                            dir = new Vector3(-0.36f, 0.52f, 0.77f).normalized;
                            break;
                        case WorkPeriod.Sunset:
                            sky = new Color(0.40f, 0.32f, 0.30f, 1f);
                            eq = new Color(0.30f, 0.24f, 0.29f, 1f);
                            grd = new Color(0.24f, 0.17f, 0.13f, 1f);
                            rim = new Color(0.72f, 0.46f, 0.34f, 1f);
                            dir = new Vector3(0.40f, 0.40f, 0.82f).normalized;
                            break;
                        default:
                            sky = new Color(0.30f, 0.33f, 0.40f, 1f);
                            eq = new Color(0.20f, 0.22f, 0.30f, 1f);
                            grd = new Color(0.22f, 0.16f, 0.12f, 1f);
                            rim = new Color(0.40f, 0.68f, 0.94f, 1f);
                            dir = new Vector3(0.56f, 0.40f, 0.72f).normalized;
                            break;
                    }
                    break;
            }

            return new MiyukiEnvironmentDirector.StageDirectionalBounceSh
            {
                skyTopBounce = sky,
                windowHorizonBounce = eq,
                warmFloorBounce = grd,
                characterRimTint = rim,
                dominantBounceDir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward
            };
        }

        public static MiyukiEnvironmentDirector.StageDirectionalBounceSh EvaluateStageDirectionalBounceShForHour(
            StudioBackdropPreset stage,
            float hour24,
            in MiyukiEnvironmentDirector.EnvironmentLookState baseState)
        {
            float h = ((hour24 % 24f) + 24f) % 24f;
            var morning = EvaluateStageDirectionalBounceSh(stage, WorkPeriod.Morning, in baseState);
            var noon = EvaluateStageDirectionalBounceSh(stage, WorkPeriod.Noon, in baseState);
            var sunset = EvaluateStageDirectionalBounceSh(stage, WorkPeriod.Sunset, in baseState);
            var night = EvaluateStageDirectionalBounceSh(stage, WorkPeriod.Night, in baseState);

            if (h >= 5.0f && h < 6.5f) return MiyukiEnvironmentDirector.StageDirectionalBounceSh.Lerp(night, morning, (h - 5.0f) / 1.5f);
            if (h >= 6.5f && h < 10.0f) return morning;
            if (h >= 10.0f && h < 11.5f) return MiyukiEnvironmentDirector.StageDirectionalBounceSh.Lerp(morning, noon, (h - 10.0f) / 1.5f);
            if (h >= 11.5f && h < 16.0f) return noon;
            if (h >= 16.0f && h < 17.5f) return MiyukiEnvironmentDirector.StageDirectionalBounceSh.Lerp(noon, sunset, (h - 16.0f) / 1.5f);
            if (h >= 17.5f && h < 19.0f) return sunset;
            if (h >= 19.0f && h < 20.5f) return MiyukiEnvironmentDirector.StageDirectionalBounceSh.Lerp(sunset, night, (h - 19.0f) / 1.5f);
            return night;
        }
    }
}
