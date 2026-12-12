using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using JoyfulPascal.Miyuki.Core;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace JoyfulPascal.Desktop.Avatar
{
    /// <summary>
    /// Configures Shiba Miyuki URP Post-Processing Profile and 3-Point Directional Lighting Rig
    /// for anime cel-shading visual parity in Studio Mode (both Edit Mode and Play Mode).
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

        [Header("Tonemapping Settings")]
        public TonemappingMode tonemappingMode = TonemappingMode.Neutral;

        [Header("Bloom Settings")]
        public float bloomThreshold = 1.25f;
        public float bloomIntensity = 0.08f;
        public float bloomScatter = 0.36f;
        public Color bloomTint = new Color(0.95f, 0.96f, 1.0f);

        [Header("Color Adjustments")]
        public float colorContrast = 34.0f;
        public float colorSaturation = 13.0f;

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
            var bridge = FindAnyObjectByType<MiyukiUnityBridge>();
            if (bridge == null || bridge.ActiveRenderProfile != ResolvedAvatarRenderProfile.SemiRealisticPbr)
            {
                ApplyCharacterMToonPolishInScene();
            }
        }

        public void SetupVolumeProfile()
        {
            if (globalVolume == null)
            {
                globalVolume = GetComponent<Volume>();
                if (globalVolume == null)
                {
                    globalVolume = gameObject.AddComponent<Volume>();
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
            if (tonemapping.mode.value != tonemappingMode || !tonemapping.mode.overrideState) { tonemapping.mode.Override(tonemappingMode); profileModified = true; }

            var bloom = GetOrAddVolumeComponent<Bloom>(profile, ref profileModified);
            if (!bloom.active) { bloom.active = true; profileModified = true; }
            if (!Mathf.Approximately(bloom.threshold.value, bloomThreshold) || !bloom.threshold.overrideState) { bloom.threshold.Override(bloomThreshold); profileModified = true; }
            if (!Mathf.Approximately(bloom.intensity.value, bloomIntensity) || !bloom.intensity.overrideState) { bloom.intensity.Override(bloomIntensity); profileModified = true; }
            if (!Mathf.Approximately(bloom.scatter.value, bloomScatter) || !bloom.scatter.overrideState) { bloom.scatter.Override(bloomScatter); profileModified = true; }
            if (bloom.tint.value != bloomTint || !bloom.tint.overrideState) { bloom.tint.Override(bloomTint); profileModified = true; }
            if (!bloom.highQualityFiltering.value || !bloom.highQualityFiltering.overrideState) { bloom.highQualityFiltering.Override(true); profileModified = true; }

            var vignette = GetOrAddVolumeComponent<Vignette>(profile, ref profileModified);
            if (!vignette.active) { vignette.active = true; profileModified = true; }
            if (!Mathf.Approximately(vignette.intensity.value, vignetteIntensity) || !vignette.intensity.overrideState) { vignette.intensity.Override(vignetteIntensity); profileModified = true; }
            if (vignette.color.value != vignetteColor || !vignette.color.overrideState) { vignette.color.Override(vignetteColor); profileModified = true; }

            var dof = GetOrAddVolumeComponent<DepthOfField>(profile, ref profileModified);
            bool wantDofActive = dofMode != DepthOfFieldMode.Off;
            if (dof.active != wantDofActive) { dof.active = wantDofActive; profileModified = true; }
            if (dof.mode.value != dofMode || !dof.mode.overrideState) { dof.mode.Override(dofMode); profileModified = true; }
            if (!Mathf.Approximately(dof.gaussianStart.value, dofGaussianStart) || !dof.gaussianStart.overrideState) { dof.gaussianStart.Override(dofGaussianStart); profileModified = true; }
            if (!Mathf.Approximately(dof.gaussianEnd.value, dofGaussianEnd) || !dof.gaussianEnd.overrideState) { dof.gaussianEnd.Override(dofGaussianEnd); profileModified = true; }

            var colorAdj = GetOrAddVolumeComponent<ColorAdjustments>(profile, ref profileModified);
            if (!colorAdj.active) { colorAdj.active = true; profileModified = true; }
            if (!Mathf.Approximately(colorAdj.contrast.value, colorContrast) || !colorAdj.contrast.overrideState) { colorAdj.contrast.Override(colorContrast); profileModified = true; }
            if (!Mathf.Approximately(colorAdj.saturation.value, colorSaturation) || !colorAdj.saturation.overrideState) { colorAdj.saturation.Override(colorSaturation); profileModified = true; }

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
            if (_activeRenderProfileOverride == ResolvedAvatarRenderProfile.SemiRealisticPbr &&
                profile != null &&
                profile.TryGet<Tonemapping>(out var pbrTonemapping) &&
                pbrTonemapping != null)
            {
                pbrTonemapping.active = true;
                pbrTonemapping.mode.Override(TonemappingMode.ACES);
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

        public void SetupLightingRig()
        {
            Color fillBounce = fillColor * (fillIntensity * 0.45f);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Color.white * ambientSkyIntensity + fillBounce * 0.35f;
            RenderSettings.ambientEquatorColor = new Color(0.6f, 0.65f, 0.75f) * ambientEquatorIntensity + fillBounce * 0.50f;
            RenderSettings.ambientGroundColor = new Color(0.200f, 0.255f, 0.333f) * ambientGroundIntensity + fillBounce * 0.25f;

            ConfigureDirectionalLight(keyLight, keyColor, keyIntensity, keyPosition, Vector3.up * 1.2f);
            DisableExtraDirectionalLight(fillLight);
            DisableExtraDirectionalLight(rimLight);

            Shader.SetGlobalColor("_MiyukiRimColor", rimColor);
            Shader.SetGlobalFloat("_MiyukiRimIntensity", rimIntensity);
            Shader.SetGlobalColor("_MiyukiFillColor", fillColor * fillIntensity);
        }

        public void SetRenderStyleTonemappingOverride(ResolvedAvatarRenderProfile renderProfile)
        {
            _activeRenderProfileOverride = renderProfile;
            SetupVolumeProfile();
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

        private static void ApplyCharacterMToonPolishInScene()
        {
            var bridge = FindAnyObjectByType<MiyukiUnityBridge>();
            if (bridge != null)
            {
                MiyukiUnityBridge.ApplyAnimeMToonPolish(bridge.AvatarRoot);
            }
        }
    }
}
