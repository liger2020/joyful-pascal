using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using JoyfulPascal.Miyuki.Core;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace JoyfulPascal.Companion
{
    /// <summary>
    /// Configures Shiba Miyuki Universal Render Pipeline (URP) Post-Processing Profile
    /// and 3-Point Directional Lighting Rig for anime cel-shading visual parity
    /// in both Edit Mode and Play Mode.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class MiyukiUrpSetup : MonoBehaviour, IMiyukiUrpRig
    {
        [Header("Volume Configuration")]
        [SerializeField] private Volume globalVolume;
        [SerializeField] private VolumeProfile profile;

        [Header("Lighting Rig References")]
        [SerializeField] private Light keyLight;
        [SerializeField] private Light fillLight;
        [SerializeField] private Light rimLight;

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

        [Header("Tonemapping Settings")]
        public TonemappingMode tonemappingMode = TonemappingMode.Neutral;

        [Header("Bloom Settings")]
        public float bloomThreshold = 1.06f;
        public float bloomIntensity = 0.25f;
        public float bloomScatter = 0.65f;
        public Color bloomTint = new Color(0.95f, 0.96f, 1.0f);

        [Header("Color Adjustments")]
        public float colorContrast = 6.0f;
        public float colorSaturation = 8.0f;

        [Header("Vignette Settings")]
        public float vignetteIntensity = 0.16f;
        public Color vignetteColor = new Color(0.04f, 0.06f, 0.12f);

        [Header("Depth of Field Settings")]
        public DepthOfFieldMode dofMode = DepthOfFieldMode.Off;
        public float dofGaussianStart = 1.8f;
        public float dofGaussianEnd = 4.5f;

        [Header("3-Point Lighting Parameters (Calibrated for MToon10)")]
        public Color keyColor = new Color(1.0f, 0.975f, 0.950f);
        public float keyIntensity = 0.85f;
        public Vector3 keyPosition = new Vector3(1.2f, 2.2f, 2.6f);

        public Color fillColor = new Color(0.860f, 0.920f, 1.0f);
        public float fillIntensity = 0.30f;
        public Vector3 fillPosition = new Vector3(-1.6f, 1.5f, 2.0f);

        public Color rimColor = new Color(0.431f, 0.906f, 0.718f);
        public float rimIntensity = 0.58f;
        public Vector3 rimPosition = new Vector3(0f, 2.2f, -2.4f);

        [Header("Ambient Lighting")]
        public float ambientSkyIntensity = 0.56f;
        public float ambientEquatorIntensity = 0.50f;
        public float ambientGroundIntensity = 0.44f;

        private ResolvedAvatarRenderProfile _activeRenderProfileOverride = ResolvedAvatarRenderProfile.AnimeToon;

        private void Awake()
        {
            ApplyStudioSetup();
        }

        private void OnEnable()
        {
            ApplyStudioSetup();
        }

        private void OnValidate()
        {
            ApplyStudioSetup();
        }

        public void ApplyStudioSetup()
        {
            SetupVolumeProfile();
            SetupLightingRig();
            var bridge = ResolvePrimaryOrBoundBridge();
            if (bridge == null || bridge.ActiveRenderProfile != ResolvedAvatarRenderProfile.SemiRealisticPbr)
            {
                ApplyCharacterMToonPolishInScene();
            }
        }

        public void SetupVolumeProfile()
        {
            var bridge = ResolvePrimaryOrBoundBridge();
            if (bridge != null && !MiyukiAvatarContext.CanWriteGlobals(bridge.AvatarContext)) return;

            MiyukiUrpSharedHelpers.EnsureGlobalVolumeAndProfile(gameObject, ref globalVolume, ref profile);
            MiyukiUrpSharedHelpers.ApplyVolumeProfileSettings(profile, BuildEffectiveSettings(), _activeRenderProfileOverride);
        }

        public void SetupLightingRig()
        {
            var bridge = ResolvePrimaryOrBoundBridge();
            bool allowGlobalWrites = bridge == null || MiyukiAvatarContext.CanWriteGlobals(bridge.AvatarContext);
            MiyukiUrpSharedHelpers.ApplyLightingRigSettings(keyLight, fillLight, rimLight, BuildEffectiveSettings(), allowGlobalWrites);
        }

        public void SetRenderStyleTonemappingOverride(ResolvedAvatarRenderProfile renderProfile)
        {
            _activeRenderProfileOverride = renderProfile;
            SetupVolumeProfile();
        }

        private MiyukiUrpEffectiveSettings BuildEffectiveSettings()
        {
            return new MiyukiUrpEffectiveSettings
            {
                BloomTint = bloomTint,
                VignetteColor = vignetteColor,
                KeyColor = keyColor,
                KeyPosition = keyPosition,
                FillColor = fillColor,
                RimColor = rimColor,
                AmbientSkyIntensity = ambientSkyIntensity,
                AmbientEquatorIntensity = ambientEquatorIntensity,
                AmbientGroundIntensity = ambientGroundIntensity,
                TonemappingMode = useCalibratedStudioLook ? tonemappingMode : BaselineTonemappingMode,
                BloomThreshold = useCalibratedStudioLook ? bloomThreshold : BaselineBloomThreshold,
                BloomIntensity = useCalibratedStudioLook ? bloomIntensity : BaselineBloomIntensity,
                BloomScatter = useCalibratedStudioLook ? bloomScatter : BaselineBloomScatter,
                ColorAdjustmentsActive = useCalibratedStudioLook,
                ColorContrast = useCalibratedStudioLook ? colorContrast : 0f,
                ColorSaturation = useCalibratedStudioLook ? colorSaturation : 0f,
                VignetteIntensity = useCalibratedStudioLook ? vignetteIntensity : BaselineVignetteIntensity,
                DofMode = useCalibratedStudioLook ? dofMode : BaselineDofMode,
                DofGaussianStart = useCalibratedStudioLook ? dofGaussianStart : BaselineDofGaussianStart,
                DofGaussianEnd = useCalibratedStudioLook ? dofGaussianEnd : BaselineDofGaussianEnd,
                KeyIntensity = useCalibratedStudioLook ? keyIntensity : BaselineKeyIntensity,
                FillIntensity = useCalibratedStudioLook ? fillIntensity : BaselineFillIntensity,
                RimIntensity = useCalibratedStudioLook ? rimIntensity : BaselineRimIntensity
            };
        }

        private MiyukiUnityBridge ResolvePrimaryOrBoundBridge()
        {
            var localBridge = GetComponent<MiyukiUnityBridge>() ?? GetComponentInParent<MiyukiUnityBridge>();
            if (localBridge != null)
            {
                return localBridge;
            }

            var bridges = FindObjectsByType<MiyukiUnityBridge>();
            for (int i = 0; i < bridges.Length; i++)
            {
                var candidate = bridges[i];
                if (candidate != null && MiyukiAvatarContext.CanWriteGlobals(candidate.AvatarContext))
                {
                    return candidate;
                }
            }
            return null;
        }

        private void ApplyCharacterMToonPolishInScene()
        {
            var bridge = ResolvePrimaryOrBoundBridge();
            if (bridge != null)
            {
                if (MiyukiAvatarContext.CanWriteGlobals(bridge.AvatarContext) &&
                    bridge.ActiveRenderProfile != ResolvedAvatarRenderProfile.SemiRealisticPbr)
                {
                    MiyukiUrpSharedHelpers.ApplySceneMToonPolish(bridge.AvatarRoot);
                }
            }
            else
            {
                var miyuki = GameObject.Find("ShibaMiyuki_V9_1");
                if (miyuki != null)
                {
                    MiyukiUrpSharedHelpers.ApplySceneMToonPolish(miyuki);
                }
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
