using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Builds and updates the Modern Loft standing architectural stage (oak wide-plank floor,
    /// concrete walls, steel-mullion window, walnut desk, and brass floor lamp).
    /// </summary>
    internal sealed class ModernLoftStageBuilder
    {
        private readonly List<UnityEngine.Object> _ownedAssets;
        private Light _modernLoftLampLight;
        private Light[] _scenePracticalLights;
        private Material _loftWindowSkyMat;
        private Material _loftLampGlowMat;
        private Material _loftCoveGlowMat;
        private Material _loftExteriorWarmGlowMat;

        public ModernLoftStageBuilder(List<UnityEngine.Object> ownedAssets)
        {
            _ownedAssets = ownedAssets;
        }

        public void ClearRefs()
        {
            _modernLoftLampLight = null;
            _scenePracticalLights = null;
            _loftWindowSkyMat = null;
            _loftLampGlowMat = null;
            _loftCoveGlowMat = null;
            _loftExteriorWarmGlowMat = null;
        }

        public void BindExistingIfNeeded(GameObject modernLoftRoot)
        {
            if (modernLoftRoot == null) return;
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0) return;
            _scenePracticalLights = modernLoftRoot.GetComponentsInChildren<Light>(true);
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0)
            {
                _modernLoftLampLight = _scenePracticalLights[0];
            }
            MeshRenderer[] mrs = modernLoftRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                Material[] mats = mrs[i] != null ? mrs[i].sharedMaterials : null;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null) continue;
                    string mn = mat.name ?? string.Empty;
                    if (_loftLampGlowMat == null && mn.IndexOf("LampGlow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _loftLampGlowMat = mat;
                    else if (_loftCoveGlowMat == null && mn.IndexOf("CoveGlow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _loftCoveGlowMat = mat;
                    else if (_loftExteriorWarmGlowMat == null && mn.IndexOf("ExteriorWarmGlow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _loftExteriorWarmGlowMat = mat;
                    else if (_loftWindowSkyMat == null && mn.IndexOf("WindowSky", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _loftWindowSkyMat = mat;
                }
            }
        }

        public GameObject EnsureBuilt(Transform parent, ref GameObject modernLoftRoot, bool active)
        {
            if (modernLoftRoot != null)
            {
                BindExistingIfNeeded(modernLoftRoot);
                return modernLoftRoot;
            }
            Transform existing = parent.Find("ModernLoftRoot");
            if (existing != null)
            {
                modernLoftRoot = existing.gameObject;
                BindExistingIfNeeded(modernLoftRoot);
                return modernLoftRoot;
            }

            var root = new GameObject("ModernLoftRoot") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.SetParent(parent, false);
            StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, root);

            Material oakFloorMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "LoftOakFloorMat", new Color(0.60f, 0.44f, 0.28f, 1f), new Color(0.38f, 0.26f, 0.16f, 1f), Color.black, 0.22f);
            Material oakPlankDarkMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "LoftOakSeamMat", new Color(0.46f, 0.32f, 0.20f, 1f), new Color(0.28f, 0.19f, 0.12f, 1f), Color.black, 0.15f);
            Material concreteMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "LoftConcreteMat", new Color(0.60f, 0.63f, 0.67f, 1f), new Color(0.40f, 0.43f, 0.48f, 1f), Color.black, 0.08f);
            Material steelMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "LoftCharcoalSteelMat", new Color(0.14f, 0.16f, 0.20f, 1f), new Color(0.08f, 0.09f, 0.12f, 1f), Color.black, 0.42f);
            Material walnutMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "LoftWalnutMat", new Color(0.34f, 0.22f, 0.14f, 1f), new Color(0.20f, 0.13f, 0.08f, 1f), Color.black, 0.28f);
            Material rugMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "LoftRugMat", new Color(0.78f, 0.76f, 0.72f, 1f), new Color(0.56f, 0.54f, 0.50f, 1f), Color.black, 0.04f);
            Material brassMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "LoftBrassMat", new Color(0.84f, 0.69f, 0.38f, 1f), new Color(0.50f, 0.39f, 0.20f, 1f), Color.black, 0.75f);
            Material lampShadeMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "LoftLampShadeMat", new Color(0.98f, 0.94f, 0.85f, 1f), new Color(0.82f, 0.75f, 0.64f, 1f), new Color(0.55f, 0.44f, 0.24f, 1f), 0.10f);
            _loftWindowSkyMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "LoftWindowSkyMat", new Color(0.52f, 0.68f, 0.88f, 1f), new Color(0.42f, 0.56f, 0.78f, 1f), new Color(0.30f, 0.40f, 0.58f, 1f), 0f, unlit: true);

            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftFloor", root.transform, new Vector3(0f, -0.02f, -0.2f), new Vector3(7.4f, 0.04f, 6.4f), oakFloorMat);
            for (int p = -2; p <= 2; p++)
            {
                StageBuilderUtilities.CreateStageBox(_ownedAssets, $"LoftOakPlank_{p + 2}", root.transform, new Vector3(p * 0.92f, 0.001f, -0.2f), new Vector3(0.018f, 0.002f, 6.2f), oakPlankDarkMat);
            }

            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftAreaRug", root.transform, new Vector3(0f, 0.004f, -0.25f), new Vector3(2.90f, 0.008f, 2.30f), rugMat);

            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftBackWallLeft", root.transform, new Vector3(-2.15f, 1.80f, -2.25f), new Vector3(3.10f, 3.60f, 0.08f), concreteMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftBackWallBottom", root.transform, new Vector3(0.75f, 0.45f, -2.25f), new Vector3(2.80f, 0.90f, 0.08f), concreteMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftBackWallTop", root.transform, new Vector3(0.75f, 3.12f, -2.25f), new Vector3(2.80f, 0.96f, 0.08f), concreteMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftBackWallRight", root.transform, new Vector3(2.85f, 1.80f, -2.25f), new Vector3(1.50f, 3.60f, 0.08f), concreteMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftSideWallLeft", root.transform, new Vector3(-3.55f, 1.80f, -0.20f), new Vector3(0.10f, 3.60f, 6.40f), concreteMat);

            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftWindowSky", root.transform, new Vector3(0.75f, 1.80f, -2.42f), new Vector3(2.75f, 2.00f, 0.04f), _loftWindowSkyMat);

            for (int c = 0; c < 4; c++)
            {
                float x = Mathf.Lerp(-0.55f, 2.05f, c / 3f);
                StageBuilderUtilities.CreateStageBox(_ownedAssets, $"LoftMullionV_{c}", root.transform, new Vector3(x, 1.78f, -2.20f), new Vector3(0.045f, 1.86f, 0.06f), steelMat);
            }
            for (int r = 0; r < 3; r++)
            {
                float y = Mathf.Lerp(0.92f, 2.64f, r / 2f);
                StageBuilderUtilities.CreateStageBox(_ownedAssets, $"LoftMullionH_{r}", root.transform, new Vector3(0.75f, y, -2.20f), new Vector3(2.65f, 0.045f, 0.06f), steelMat);
            }

            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftWalnutDeskTop", root.transform, new Vector3(1.10f, 0.74f, -1.25f), new Vector3(1.18f, 0.045f, 0.58f), walnutMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftDeskLegL", root.transform, new Vector3(0.56f, 0.36f, -1.25f), new Vector3(0.04f, 0.72f, 0.50f), steelMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftDeskLegR", root.transform, new Vector3(1.64f, 0.36f, -1.25f), new Vector3(0.04f, 0.72f, 0.50f), steelMat);

            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftGalleryFrame", root.transform, new Vector3(-1.45f, 1.62f, -2.18f), new Vector3(0.56f, 0.72f, 0.03f), steelMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftGalleryCanvas", root.transform, new Vector3(-1.45f, 1.62f, -2.16f), new Vector3(0.48f, 0.64f, 0.015f), rugMat);

            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftLampBase", root.transform, new Vector3(-1.18f, 0.02f, -1.35f), new Vector3(0.28f, 0.04f, 0.28f), brassMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "LoftLampPole", root.transform, new Vector3(-1.18f, 0.92f, -1.35f), new Vector3(0.032f, 1.80f, 0.032f), brassMat);

            StageBuilderUtilities.CreateStagePrimitive(_ownedAssets, PrimitiveType.Cylinder, "LoftLampShade", root.transform, new Vector3(-1.18f, 1.82f, -1.35f), new Vector3(0.32f, 0.16f, 0.32f), lampShadeMat);

            var lampGo = new GameObject("ModernLoftFloorLampLight") { hideFlags = HideFlags.HideAndDontSave };
            lampGo.transform.SetParent(root.transform, false);
            lampGo.transform.localPosition = new Vector3(-1.18f, 1.72f, -1.30f);
            _modernLoftLampLight = lampGo.AddComponent<Light>();
            _modernLoftLampLight.type = LightType.Point;
            _modernLoftLampLight.color = new Color(1.0f, 0.84f, 0.58f);
            _modernLoftLampLight.intensity = 1.0f;
            _modernLoftLampLight.range = 4.5f;
            _modernLoftLampLight.shadows = LightShadows.None;
            StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, lampGo);

            modernLoftRoot = root;
            modernLoftRoot.SetActive(active);
            return modernLoftRoot;
        }

        public void ApplyMood(string lowerMood, Color lampCol)
        {
            float scale = lowerMood.Contains("daylight") ? 0.55f : 1.15f;
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0)
            {
                for (int i = 0; i < _scenePracticalLights.Length; i++)
                {
                    Light l = _scenePracticalLights[i];
                    if (l == null) continue;
                    bool isWinBounce = (l.name ?? string.Empty).IndexOf("WindowBounce", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    l.color = isWinBounce
                        ? (lowerMood.Contains("sunset") ? new Color(1.0f, 0.68f, 0.44f) : new Color(0.76f, 0.86f, 1.0f))
                        : Color.Lerp(lampCol, new Color(1.0f, 0.84f, 0.56f), 0.45f);
                    l.intensity = isWinBounce ? (lowerMood.Contains("daylight") ? 1.05f : 0.65f) : (l.type == LightType.Spot ? 1.65f : 1.25f) * scale;
                }
            }
            else if (_modernLoftLampLight != null)
            {
                _modernLoftLampLight.color = lampCol;
                _modernLoftLampLight.intensity = scale;
            }
            if (_loftWindowSkyMat != null)
            {
                Color loftSky = lowerMood.Contains("sunset")
                    ? new Color(0.95f, 0.56f, 0.38f, 1f)
                    : (lowerMood.Contains("daylight")
                        ? new Color(0.72f, 0.88f, 1.0f, 1f)
                        : (lowerMood.Contains("midnight") || lowerMood.Contains("neon")
                            ? new Color(0.12f, 0.20f, 0.42f, 1f)
                            : new Color(0.24f, 0.34f, 0.54f, 1f)));
                StageBuilderUtilities.SetMatColor(_loftWindowSkyMat, loftSky);
            }
            bool isDayMood = lowerMood.Contains("daylight");
            if (_loftCoveGlowMat != null && _loftCoveGlowMat.HasProperty("_EmissionColor"))
                _loftCoveGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.82f, 0.48f, 1f) * (1.85f * (isDayMood ? 0.26f : 1.0f)));
            if (_loftExteriorWarmGlowMat != null && _loftExteriorWarmGlowMat.HasProperty("_EmissionColor"))
                _loftExteriorWarmGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.80f, 0.44f, 1f) * (1.45f * (isDayMood ? 0.14f : 1.0f)));
        }

        public void UpdateWorkPeriodVisuals(Color skyCol, float lampBoost)
        {
            WorkPeriod inferred = lampBoost <= 0.55f ? WorkPeriod.Noon
                : (lampBoost <= 0.85f ? WorkPeriod.Morning : (lampBoost <= 1.20f ? WorkPeriod.Sunset : WorkPeriod.Night));
            UpdateWorkPeriodVisuals(inferred, skyCol, lampBoost);
        }

        public void UpdateWorkPeriodVisuals(WorkPeriod period, Color skyCol, float lampBoost)
        {
            if (_loftWindowSkyMat != null) StageBuilderUtilities.SetMatColor(_loftWindowSkyMat, skyCol);
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0)
            {
                for (int i = 0; i < _scenePracticalLights.Length; i++)
                {
                    Light l = _scenePracticalLights[i];
                    if (l == null) continue;
                    bool isWinBounce = (l.name ?? string.Empty).IndexOf("WindowBounce", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isWinBounce)
                    {
                        l.color = skyCol;
                        l.intensity = Mathf.Lerp(1.10f, 0.55f, Mathf.Clamp01((lampBoost - 0.45f) / 0.85f));
                    }
                    else
                    {
                        l.intensity = (l.type == LightType.Spot ? 1.45f : 1.10f) * lampBoost;
                    }
                }
            }
            else if (_modernLoftLampLight != null)
            {
                _modernLoftLampLight.intensity = 0.85f * lampBoost;
            }
            if (_loftLampGlowMat != null && _loftLampGlowMat.HasProperty("_EmissionColor"))
            {
                _loftLampGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.84f, 0.56f, 1f) * (1.65f * lampBoost));
            }
            if (_loftCoveGlowMat != null && _loftCoveGlowMat.HasProperty("_EmissionColor"))
            {
                float coveScale = period == WorkPeriod.Noon ? 0.22f : (period == WorkPeriod.Morning ? 0.38f : (period == WorkPeriod.Sunset ? 0.90f : 1.0f));
                _loftCoveGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.82f, 0.48f, 1f) * (1.85f * coveScale));
            }
            if (_loftExteriorWarmGlowMat != null && _loftExteriorWarmGlowMat.HasProperty("_EmissionColor"))
            {
                float extScale = period == WorkPeriod.Noon ? 0.10f : (period == WorkPeriod.Morning ? 0.22f : (period == WorkPeriod.Sunset ? 0.85f : 1.0f));
                _loftExteriorWarmGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.80f, 0.44f, 1f) * (1.45f * extScale));
            }
        }
    }
}
