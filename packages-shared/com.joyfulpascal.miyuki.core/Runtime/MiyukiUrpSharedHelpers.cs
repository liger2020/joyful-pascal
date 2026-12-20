using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace JoyfulPascal.Miyuki.Core
{
    public struct MiyukiUrpEffectiveSettings
    {
        public TonemappingMode TonemappingMode;
        public float BloomThreshold;
        public float BloomIntensity;
        public float BloomScatter;
        public Color BloomTint;
        public bool ColorAdjustmentsActive;
        public float ColorContrast;
        public float ColorSaturation;
        public float VignetteIntensity;
        public Color VignetteColor;
        public DepthOfFieldMode DofMode;
        public float DofGaussianStart;
        public float DofGaussianEnd;
        public Color KeyColor;
        public float KeyIntensity;
        public Vector3 KeyPosition;
        public Color FillColor;
        public float FillIntensity;
        public Color RimColor;
        public float RimIntensity;
        public float AmbientSkyIntensity;
        public float AmbientEquatorIntensity;
        public float AmbientGroundIntensity;
    }

    /// <summary>
    /// Shared URP VolumeProfile, 3-point lighting rig, and MToon scene polish helpers
    /// used by Desktop and Studio MiyukiUrpSetup components.
    /// </summary>
    public static class MiyukiUrpSharedHelpers
    {
        public static readonly Color DefaultSplitToningShadows = new Color(0.46f, 0.49f, 0.56f, 1f);
        public static readonly Color DefaultSplitToningHighlights = new Color(0.54f, 0.51f, 0.47f, 1f);
        public const float DefaultSplitToningBalance = 0f;

        public static void EnsureGlobalVolumeAndProfile(
            GameObject hostGo,
            ref Volume globalVolume,
            ref VolumeProfile profile)
        {
            if (hostGo == null) return;

            if (globalVolume == null)
            {
                globalVolume = hostGo.GetComponent<Volume>();
                if (globalVolume == null)
                {
                    globalVolume = hostGo.AddComponent<Volume>();
                }
            }

            globalVolume.isGlobal = true;
            globalVolume.priority = 1.0f;

            if (profile == null)
            {
                profile = globalVolume.sharedProfile;
            }
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.name = "MiyukiStudioProfile";
            }
            if (globalVolume.sharedProfile != profile)
            {
                globalVolume.sharedProfile = profile;
            }
        }

        public static void ApplyVolumeProfileSettings(
            VolumeProfile profile,
            in MiyukiUrpEffectiveSettings settings,
            ResolvedAvatarRenderProfile renderProfileOverride)
        {
            if (profile == null) return;

            bool profileModified = false;
            if (profile.components != null)
            {
                for (int i = profile.components.Count - 1; i >= 0; i--)
                {
                    if (profile.components[i] == null)
                    {
                        profile.components.RemoveAt(i);
                        profileModified = true;
                    }
                }
            }

            var tonemapping = GetOrAddVolumeComponent<Tonemapping>(profile, ref profileModified);
            if (!tonemapping.active) { tonemapping.active = true; profileModified = true; }
            if (tonemapping.mode.value != settings.TonemappingMode || !tonemapping.mode.overrideState)
            {
                tonemapping.mode.Override(settings.TonemappingMode);
                profileModified = true;
            }

            var bloom = GetOrAddVolumeComponent<Bloom>(profile, ref profileModified);
            if (!bloom.active) { bloom.active = true; profileModified = true; }
            if (!Mathf.Approximately(bloom.threshold.value, settings.BloomThreshold) || !bloom.threshold.overrideState) { bloom.threshold.Override(settings.BloomThreshold); profileModified = true; }
            if (!Mathf.Approximately(bloom.intensity.value, settings.BloomIntensity) || !bloom.intensity.overrideState) { bloom.intensity.Override(settings.BloomIntensity); profileModified = true; }
            if (!Mathf.Approximately(bloom.scatter.value, settings.BloomScatter) || !bloom.scatter.overrideState) { bloom.scatter.Override(settings.BloomScatter); profileModified = true; }
            if (bloom.tint.value != settings.BloomTint || !bloom.tint.overrideState) { bloom.tint.Override(settings.BloomTint); profileModified = true; }
            if (!bloom.highQualityFiltering.value || !bloom.highQualityFiltering.overrideState) { bloom.highQualityFiltering.Override(true); profileModified = true; }

            var vignette = GetOrAddVolumeComponent<Vignette>(profile, ref profileModified);
            if (!vignette.active) { vignette.active = true; profileModified = true; }
            if (!Mathf.Approximately(vignette.intensity.value, settings.VignetteIntensity) || !vignette.intensity.overrideState) { vignette.intensity.Override(settings.VignetteIntensity); profileModified = true; }
            if (vignette.color.value != settings.VignetteColor || !vignette.color.overrideState) { vignette.color.Override(settings.VignetteColor); profileModified = true; }

            var dof = GetOrAddVolumeComponent<DepthOfField>(profile, ref profileModified);
            bool wantDofActive = settings.DofMode != DepthOfFieldMode.Off;
            if (dof.active != wantDofActive) { dof.active = wantDofActive; profileModified = true; }
            if (dof.mode.value != settings.DofMode || !dof.mode.overrideState) { dof.mode.Override(settings.DofMode); profileModified = true; }
            if (!Mathf.Approximately(dof.gaussianStart.value, settings.DofGaussianStart) || !dof.gaussianStart.overrideState) { dof.gaussianStart.Override(settings.DofGaussianStart); profileModified = true; }
            if (!Mathf.Approximately(dof.gaussianEnd.value, settings.DofGaussianEnd) || !dof.gaussianEnd.overrideState) { dof.gaussianEnd.Override(settings.DofGaussianEnd); profileModified = true; }

            var colorAdj = GetOrAddVolumeComponent<ColorAdjustments>(profile, ref profileModified);
            if (colorAdj.active != settings.ColorAdjustmentsActive) { colorAdj.active = settings.ColorAdjustmentsActive; profileModified = true; }
            if (!Mathf.Approximately(colorAdj.contrast.value, settings.ColorContrast) || !colorAdj.contrast.overrideState) { colorAdj.contrast.Override(settings.ColorContrast); profileModified = true; }
            if (!Mathf.Approximately(colorAdj.saturation.value, settings.ColorSaturation) || !colorAdj.saturation.overrideState) { colorAdj.saturation.Override(settings.ColorSaturation); profileModified = true; }

            // URP 17.6 ScreenSpaceLensFlare defaults strictly OFF (CozyStudyDesk default & Overlay);
            // enabled selectively per stage (NightBalcony, CrystalHoloStage, CafeWindow) via ApplyStageLensFlare.
            var lensFlare = GetOrAddVolumeComponent<ScreenSpaceLensFlare>(profile, ref profileModified);
            if (lensFlare.active) { lensFlare.active = false; profileModified = true; }
            if (!Mathf.Approximately(lensFlare.intensity.value, 0f) || !lensFlare.intensity.overrideState)
            {
                lensFlare.intensity.Override(0f);
                profileModified = true;
            }

            var splitToning = GetOrAddVolumeComponent<SplitToning>(profile, ref profileModified);
            if (!settings.ColorAdjustmentsActive)
            {
                if (splitToning.active) { splitToning.active = false; profileModified = true; }
            }
            else
            {
                if (!splitToning.active) { splitToning.active = true; profileModified = true; }
                if (!splitToning.shadows.overrideState) { splitToning.shadows.Override(DefaultSplitToningShadows); profileModified = true; }
                if (!splitToning.highlights.overrideState) { splitToning.highlights.Override(DefaultSplitToningHighlights); profileModified = true; }
                if (!splitToning.balance.overrideState) { splitToning.balance.Override(DefaultSplitToningBalance); profileModified = true; }
            }

#if UNITY_EDITOR
            if (profileModified && !Application.isPlaying && AssetDatabase.Contains(profile))
            {
                EditorUtility.SetDirty(profile);
                if (profile.components != null)
                {
                    foreach (var comp in profile.components)
                    {
                        if (comp != null) EditorUtility.SetDirty(comp);
                    }
                }
            }
#endif
            if (renderProfileOverride == ResolvedAvatarRenderProfile.SemiRealisticPbr)
            {
                if (profile.TryGet<Tonemapping>(out var pbrTonemapping) && pbrTonemapping != null)
                {
                    pbrTonemapping.active = true;
                    pbrTonemapping.mode.Override(TonemappingMode.ACES);
                }
                if (profile.TryGet<ColorAdjustments>(out var pbrColorAdj) && pbrColorAdj != null && pbrColorAdj.active)
                {
                    // Clamp aggressive AnimeToon contrast (+34 on Desktop) under ACES so PBR skin never crushes
                    pbrColorAdj.contrast.Override(Mathf.Clamp(settings.ColorContrast, -10f, 7.5f));
                    pbrColorAdj.saturation.Override(Mathf.Clamp(settings.ColorSaturation, -10f, 6.0f));
                }
            }
        }

        /// <summary>
        /// Configures subtle bloom-coupled URP 17.6 ScreenSpaceLensFlare selectively for bright
        /// atmospheric stages (NightBalcony, CrystalHoloStage, CafeWindow), keeping it strictly disabled
        /// on CozyStudyDesk default and Overlay/AR modes.
        /// </summary>
        public static void ApplyStageLensFlare(
            VolumeProfile profile,
            bool enable,
            float intensity = 0.16f,
            Color? tint = null,
            float streaksIntensity = 0.18f)
        {
            if (profile == null) return;
            bool ignoredModified = false;
            var flare = GetOrAddVolumeComponent<ScreenSpaceLensFlare>(profile, ref ignoredModified);
            if (flare == null) return;

            if (!enable)
            {
                flare.active = false;
                flare.intensity.Override(0f);
                return;
            }

            flare.active = true;
            flare.intensity.Override(Mathf.Clamp(intensity, 0.14f, 0.20f));
            flare.tintColor.Override(tint ?? new Color(0.96f, 0.92f, 1.0f, 1f));
            flare.bloomMip.Override(1);
            flare.firstFlareIntensity.Override(0.55f);
            flare.secondaryFlareIntensity.Override(0.35f);
            flare.warpedFlareIntensity.Override(0.22f);
            flare.samples.Override(2);
            flare.sampleDimmer.Override(0.55f);
            flare.vignetteEffect.Override(0.85f);
            flare.streaksIntensity.Override(Mathf.Clamp(streaksIntensity, 0f, 0.35f));
            flare.streaksLength.Override(0.38f);
            flare.streaksOrientation.Override(0f);
            flare.streaksThreshold.Override(0.45f);
            flare.resolution.Override(ScreenSpaceLensFlareResolution.Quarter);
            flare.chromaticAbberationIntensity.Override(0.25f);
        }

        /// <summary>
        /// Updates filmic URP SplitToning shadow/highlight tints and balance on the active VolumeProfile.
        /// Mirrored identically inside MiyukiOverlaySsaaRenderFeature / MiyukiOverlaySsaaDownsample.
        /// </summary>
        public static void ApplySplitToning(
            VolumeProfile profile,
            Color shadows,
            Color highlights,
            float balance,
            bool active = true)
        {
            if (profile == null) return;
            bool ignoredModified = false;
            var st = GetOrAddVolumeComponent<SplitToning>(profile, ref ignoredModified);
            if (st == null) return;
            st.active = active;
            st.shadows.Override(new Color(Mathf.Clamp01(shadows.r), Mathf.Clamp01(shadows.g), Mathf.Clamp01(shadows.b), 1f));
            st.highlights.Override(new Color(Mathf.Clamp01(highlights.r), Mathf.Clamp01(highlights.g), Mathf.Clamp01(highlights.b), 1f));
            st.balance.Override(Mathf.Clamp(balance, -100f, 100f));
        }

        public static void ApplyLightingRigSettings(
            Light keyLight,
            Light fillLight,
            Light rimLight,
            in MiyukiUrpEffectiveSettings settings,
            bool allowGlobalWrites = true)
        {
            if (allowGlobalWrites)
            {
                Color fillBounce = settings.FillColor * (settings.FillIntensity * 0.45f);
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientSkyColor = Color.white * settings.AmbientSkyIntensity + fillBounce * 0.35f;
                RenderSettings.ambientEquatorColor = new Color(0.6f, 0.65f, 0.75f) * settings.AmbientEquatorIntensity + fillBounce * 0.50f;
                RenderSettings.ambientGroundColor = new Color(0.200f, 0.255f, 0.333f) * settings.AmbientGroundIntensity + fillBounce * 0.25f;
            }

            ConfigureDirectionalLight(keyLight, settings.KeyColor, settings.KeyIntensity, settings.KeyPosition, Vector3.up * 1.2f);
            DisableExtraDirectionalLight(fillLight);
            DisableExtraDirectionalLight(rimLight);

            if (allowGlobalWrites)
            {
                Shader.SetGlobalColor("_MiyukiRimColor", settings.RimColor);
                Shader.SetGlobalFloat("_MiyukiRimIntensity", settings.RimIntensity);
                Shader.SetGlobalColor("_MiyukiFillColor", settings.FillColor * settings.FillIntensity);
            }
        }

        public static void ApplySceneMToonPolish(GameObject targetRoot)
        {
            if (targetRoot != null)
            {
                MiyukiMToonPolishUtility.ApplyAnimeMToonPolish(targetRoot);
            }
        }

        private static T GetOrAddVolumeComponent<T>(VolumeProfile targetProfile, ref bool modified) where T : VolumeComponent
        {
            if (targetProfile.TryGet<T>(out var existing) && existing != null)
            {
                return existing;
            }

            T created = targetProfile.Add<T>(true);
            modified = true;
#if UNITY_EDITOR
            if (!Application.isPlaying && AssetDatabase.Contains(targetProfile) && created != null && !AssetDatabase.Contains(created))
            {
                created.hideFlags = HideFlags.HideInHierarchy | HideFlags.HideInInspector;
                AssetDatabase.AddObjectToAsset(created, targetProfile);
            }
#endif
            return created;
        }

        private static void ConfigureDirectionalLight(Light light, Color color, float intensity, Vector3 position, Vector3 target)
        {
            if (light == null) return;
            light.enabled = true;
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.transform.position = position;
            light.transform.LookAt(target);
        }

        private static void DisableExtraDirectionalLight(Light light)
        {
            if (light == null) return;
            light.type = LightType.Point;
            light.intensity = 0f;
            light.enabled = false;
        }
    }
}
