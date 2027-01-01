using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.Rendering.Universal;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace JoyfulPascal.Companion
{
    /// <summary>
    /// Concrete Studio URP Post-Processing &amp; 3-Point Lighting Rig component.
    /// Preserves the Studio scene script GUID, calibrated Studio defaults, and all 11
    /// canonical Android/WebGL <c>Baseline*</c> contract constants.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class MiyukiUrpSetup : MiyukiUrpSetupBase
    {
        // Canonical Android/WebGL URP baseline specs (preserved for contract parity when useCalibratedStudioLook is false)
        public const TonemappingMode BaselineTonemappingMode = TonemappingMode.Neutral;
        public const float BaselineBloomThreshold = 0.88f;
        public const float BaselineBloomIntensity = 0.65f;
        public const float BaselineBloomScatter = 0.65f;
        public const float BaselineVignetteIntensity = 0.24f;
        public const DepthOfFieldMode BaselineDofMode = DepthOfFieldMode.Gaussian;
        public const float BaselineDofGaussianStart = 1.8f;
        public const float BaselineDofGaussianEnd = 4.5f;
        public const float BaselineKeyIntensity = 1.45f;
        public const float BaselineFillIntensity = 0.75f;
        public const float BaselineRimIntensity = 0.85f;

        [Header("Calibration Profile")]
        [Tooltip("Uses calibrated non-blown-out, DoF-free MToon10 studio settings when true; falls back to Baseline* spec constants when false.")]
        public bool useCalibratedStudioLook = true;

        public MiyukiUrpSetup()
        {
            bloomThreshold = 1.06f;
            bloomIntensity = 0.25f;
            bloomScatter = 0.65f;
            colorContrast = 6.0f;
            colorSaturation = 8.0f;
        }

        protected override MiyukiUrpEffectiveSettings BuildEffectiveSettings()
        {
            MiyukiUrpEffectiveSettings settings = base.BuildEffectiveSettings();
            if (!useCalibratedStudioLook)
            {
                settings.TonemappingMode = BaselineTonemappingMode;
                settings.BloomThreshold = BaselineBloomThreshold;
                settings.BloomIntensity = BaselineBloomIntensity;
                settings.BloomScatter = BaselineBloomScatter;
                settings.ColorAdjustmentsActive = false;
                settings.ColorContrast = 0f;
                settings.ColorSaturation = 0f;
                settings.VignetteIntensity = BaselineVignetteIntensity;
                settings.DofMode = BaselineDofMode;
                settings.DofGaussianStart = BaselineDofGaussianStart;
                settings.DofGaussianEnd = BaselineDofGaussianEnd;
                settings.KeyIntensity = BaselineKeyIntensity;
                settings.FillIntensity = BaselineFillIntensity;
                settings.RimIntensity = BaselineRimIntensity;
            }
            return settings;
        }

        protected override void OnApplyCharacterMToonPolishWhenNoBridge()
        {
            var miyuki = GameObject.Find("ShibaMiyuki_V9_1");
            if (miyuki != null)
            {
                MiyukiUrpSharedHelpers.ApplySceneMToonPolish(miyuki);
            }
        }

#if UNITY_EDITOR
        [MenuItem("Miyuki Studio/Setup URP Studio & Post-Processing")]
        public static void BatchSetupUrpStudio()
        {
            Debug.Log("[MiyukiUrpSetup] Configuring URP Post-Processing Profile and 3-Point Lighting Rig...");

            var studioObj = GameObject.Find("MiyukiStudioRig");
            if (studioObj == null)
            {
                studioObj = new GameObject("MiyukiStudioRig");
            }

            var setup = studioObj.GetComponent<MiyukiUrpSetup>();
            if (setup == null)
            {
                setup = studioObj.AddComponent<MiyukiUrpSetup>();
            }

            setup.ApplyStudioSetup();
            AssetDatabase.SaveAssets();

            Debug.Log("[MiyukiUrpSetup] URP Studio Setup completed successfully.");
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(0);
            }
        }
#endif
    }
}
