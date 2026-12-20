using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Builds and updates the Cafe Window standing stage (timber floor, plaster wainscot,
    /// brass-mullion window, street bokeh orbs, bistro table, espresso cup, and pendant lamp).
    /// </summary>
    internal sealed class CafeWindowStageBuilder
    {
        private readonly List<UnityEngine.Object> _ownedAssets;
        private Light _cafePendantLight;
        private Light[] _scenePracticalLights;
        private Material _cafeWindowSkyMat;
        private Material _cafePendantGlowMat;
        private Material _cafeCoveGlowMat;
        private Material _cafeStreetLampGlowMat;
        private Material[] _cafeBokehMats;

        public CafeWindowStageBuilder(List<UnityEngine.Object> ownedAssets)
        {
            _ownedAssets = ownedAssets;
        }

        public void ClearRefs()
        {
            _cafePendantLight = null;
            _scenePracticalLights = null;
            _cafeWindowSkyMat = null;
            _cafePendantGlowMat = null;
            _cafeCoveGlowMat = null;
            _cafeStreetLampGlowMat = null;
            _cafeBokehMats = null;
        }

        public void BindExistingIfNeeded(GameObject cafeWindowRoot)
        {
            if (cafeWindowRoot == null) return;
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0) return;
            _scenePracticalLights = cafeWindowRoot.GetComponentsInChildren<Light>(true);
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0)
            {
                _cafePendantLight = _scenePracticalLights[0];
            }
            MeshRenderer[] mrs = cafeWindowRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                Material[] mats = mrs[i] != null ? mrs[i].sharedMaterials : null;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null) continue;
                    string mn = mat.name ?? string.Empty;
                    if (_cafePendantGlowMat == null && mn.IndexOf("PendantGlow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _cafePendantGlowMat = mat;
                    else if (_cafeCoveGlowMat == null && mn.IndexOf("CoveGlow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _cafeCoveGlowMat = mat;
                    else if (_cafeStreetLampGlowMat == null && mn.IndexOf("StreetLampGlow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _cafeStreetLampGlowMat = mat;
                    else if (_cafeWindowSkyMat == null && mn.IndexOf("WindowSky", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _cafeWindowSkyMat = mat;
                }
            }
        }

        public GameObject EnsureBuilt(Transform parent, ref GameObject cafeWindowRoot, bool active)
        {
            if (cafeWindowRoot != null)
            {
                BindExistingIfNeeded(cafeWindowRoot);
                return cafeWindowRoot;
            }
            Transform existing = parent.Find("CafeWindowRoot");
            if (existing != null)
            {
                cafeWindowRoot = existing.gameObject;
                BindExistingIfNeeded(cafeWindowRoot);
                return cafeWindowRoot;
            }

            var root = new GameObject("CafeWindowRoot") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.SetParent(parent, false);
            StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, root);

            Material floorMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "CafeTimberFloorMat", new Color(0.42f, 0.28f, 0.17f, 1f), new Color(0.26f, 0.16f, 0.10f, 1f), Color.black, 0.20f);
            Material plasterMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "CafePlasterWallMat", new Color(0.90f, 0.85f, 0.77f, 1f), new Color(0.68f, 0.62f, 0.54f, 1f), Color.black, 0.05f);
            Material wainscotMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "CafeWainscotMat", new Color(0.32f, 0.20f, 0.12f, 1f), new Color(0.18f, 0.11f, 0.06f, 1f), Color.black, 0.22f);
            Material brassMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "CafeBrassMat", new Color(0.86f, 0.68f, 0.34f, 1f), new Color(0.54f, 0.38f, 0.18f, 1f), Color.black, 0.78f);
            Material bistroMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "CafeBistroTableMat", new Color(0.52f, 0.34f, 0.20f, 1f), new Color(0.32f, 0.20f, 0.11f, 1f), Color.black, 0.32f);
            Material ceramicMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "CafeCeramicCupMat", new Color(0.96f, 0.94f, 0.90f, 1f), new Color(0.76f, 0.73f, 0.68f, 1f), Color.black, 0.58f);
            Material pendantGlassMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "CafePendantAmberMat", new Color(1.0f, 0.82f, 0.44f, 1f), new Color(0.88f, 0.58f, 0.22f, 1f), new Color(0.82f, 0.52f, 0.16f, 1f), 0.40f);
            _cafeWindowSkyMat = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, "CafeWindowSkyMat", new Color(0.84f, 0.54f, 0.36f, 1f), new Color(0.62f, 0.36f, 0.24f, 1f), new Color(0.45f, 0.26f, 0.16f, 1f), 0f, unlit: true);

            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeFloor", root.transform, new Vector3(0f, -0.02f, -0.2f), new Vector3(7.4f, 0.04f, 6.4f), floorMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeWainscotBack", root.transform, new Vector3(0f, 0.44f, -2.20f), new Vector3(7.2f, 0.88f, 0.08f), wainscotMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeWallLeft", root.transform, new Vector3(-2.35f, 2.20f, -2.20f), new Vector3(2.50f, 2.65f, 0.08f), plasterMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeWallRight", root.transform, new Vector3(2.35f, 2.20f, -2.20f), new Vector3(2.50f, 2.65f, 0.08f), plasterMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeWallHeader", root.transform, new Vector3(0f, 3.18f, -2.20f), new Vector3(2.30f, 0.70f, 0.08f), plasterMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeStreetBackdrop", root.transform, new Vector3(0f, 1.85f, -2.55f), new Vector3(2.60f, 2.15f, 0.04f), _cafeWindowSkyMat);

            _cafeBokehMats = new Material[6];
            for (int i = 0; i < 6; i++)
            {
                Color orbCol = (i % 2 == 0) ? new Color(1.0f, 0.78f, 0.36f, 0.85f) : new Color(0.98f, 0.62f, 0.42f, 0.85f);
                _cafeBokehMats[i] = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, $"CafeStreetBokehMat_{i}", orbCol, orbCol, orbCol * 0.9f, 0f, unlit: true);
                float bx = Mathf.Lerp(-0.90f, 0.90f, i / 5f);
                float by = 1.25f + (i % 3) * 0.34f;
                float bs = 0.14f + (i % 2) * 0.08f;
                StageBuilderUtilities.CreateStagePrimitive(_ownedAssets, PrimitiveType.Sphere, $"CafeStreetBokeh_{i}", root.transform, new Vector3(bx, by, -2.44f), new Vector3(bs, bs, 0.03f), _cafeBokehMats[i]);
            }

            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeWindowSill", root.transform, new Vector3(0f, 0.90f, -2.14f), new Vector3(2.40f, 0.06f, 0.16f), wainscotMat);
            for (int c = 0; c < 3; c++)
            {
                float wx = Mathf.Lerp(-1.08f, 1.08f, c / 2f);
                StageBuilderUtilities.CreateStageBox(_ownedAssets, $"CafeBrassMullionV_{c}", root.transform, new Vector3(wx, 1.86f, -2.14f), new Vector3(0.04f, 1.92f, 0.05f), brassMat);
            }
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeBrassMullionMid", root.transform, new Vector3(0f, 1.86f, -2.14f), new Vector3(2.20f, 0.04f, 0.05f), brassMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeBrassArchTop", root.transform, new Vector3(0f, 2.80f, -2.14f), new Vector3(2.24f, 0.07f, 0.06f), brassMat);

            StageBuilderUtilities.CreateStagePrimitive(_ownedAssets, PrimitiveType.Cylinder, "CafeBistroTableTop", root.transform, new Vector3(0.86f, 0.74f, -1.12f), new Vector3(0.68f, 0.025f, 0.68f), bistroMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeBistroPedestal", root.transform, new Vector3(0.86f, 0.36f, -1.12f), new Vector3(0.06f, 0.72f, 0.06f), wainscotMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafeBistroFoot", root.transform, new Vector3(0.86f, 0.02f, -1.12f), new Vector3(0.42f, 0.03f, 0.42f), wainscotMat);

            StageBuilderUtilities.CreateStagePrimitive(_ownedAssets, PrimitiveType.Cylinder, "CafeEspressoSaucer", root.transform, new Vector3(0.76f, 0.77f, -1.04f), new Vector3(0.14f, 0.008f, 0.14f), ceramicMat);
            StageBuilderUtilities.CreateStagePrimitive(_ownedAssets, PrimitiveType.Cylinder, "CafeEspressoCup", root.transform, new Vector3(0.76f, 0.81f, -1.04f), new Vector3(0.085f, 0.038f, 0.085f), ceramicMat);

            StageBuilderUtilities.CreateStageBox(_ownedAssets, "CafePendantCord", root.transform, new Vector3(-0.78f, 2.68f, -1.05f), new Vector3(0.015f, 1.15f, 0.015f), brassMat);
            StageBuilderUtilities.CreateStagePrimitive(_ownedAssets, PrimitiveType.Sphere, "CafePendantAmberDome", root.transform, new Vector3(-0.78f, 2.08f, -1.05f), new Vector3(0.24f, 0.18f, 0.24f), pendantGlassMat);

            var pendGo = new GameObject("CafePendantAmberLight") { hideFlags = HideFlags.HideAndDontSave };
            pendGo.transform.SetParent(root.transform, false);
            pendGo.transform.localPosition = new Vector3(-0.78f, 1.98f, -1.05f);
            _cafePendantLight = pendGo.AddComponent<Light>();
            _cafePendantLight.type = LightType.Point;
            _cafePendantLight.color = new Color(1.0f, 0.76f, 0.40f);
            _cafePendantLight.intensity = 1.25f;
            _cafePendantLight.range = 4.2f;
            _cafePendantLight.shadows = LightShadows.None;
            StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, pendGo);

            cafeWindowRoot = root;
            cafeWindowRoot.SetActive(active);
            return cafeWindowRoot;
        }

        public void ApplyMood(string lowerMood, Color lampCol)
        {
            float scale = lowerMood.Contains("daylight") ? 0.65f : 1.25f;
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0)
            {
                for (int i = 0; i < _scenePracticalLights.Length; i++)
                {
                    Light l = _scenePracticalLights[i];
                    if (l == null) continue;
                    bool isWinBounce = (l.name ?? string.Empty).IndexOf("WindowBounce", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    l.color = isWinBounce
                        ? (lowerMood.Contains("sunset") ? new Color(1.0f, 0.72f, 0.44f) : new Color(0.88f, 0.90f, 0.96f))
                        : Color.Lerp(lampCol, new Color(1.0f, 0.74f, 0.36f), 0.55f);
                    l.intensity = isWinBounce ? 0.80f : (l.type == LightType.Spot ? 1.65f : 1.05f) * scale;
                }
            }
            else if (_cafePendantLight != null)
            {
                _cafePendantLight.color = Color.Lerp(lampCol, new Color(1.0f, 0.72f, 0.34f), 0.55f);
                _cafePendantLight.intensity = lowerMood.Contains("daylight") ? 0.70f : 1.35f;
            }
            if (_cafeWindowSkyMat != null)
            {
                Color cafeSky = lowerMood.Contains("sunset")
                    ? new Color(0.96f, 0.58f, 0.34f, 1f)
                    : (lowerMood.Contains("daylight")
                        ? new Color(0.84f, 0.92f, 1.0f, 1f)
                        : new Color(0.18f, 0.22f, 0.38f, 1f));
                StageBuilderUtilities.SetMatColor(_cafeWindowSkyMat, cafeSky);
            }
            bool isDayMood = lowerMood.Contains("daylight");
            if (_cafeCoveGlowMat != null && _cafeCoveGlowMat.HasProperty("_EmissionColor"))
                _cafeCoveGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.82f, 0.48f, 1f) * (1.85f * (isDayMood ? 0.28f : 1.0f)));
            if (_cafeStreetLampGlowMat != null && _cafeStreetLampGlowMat.HasProperty("_EmissionColor"))
                _cafeStreetLampGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.80f, 0.42f, 1f) * (2.35f * (isDayMood ? 0.14f : 1.0f)));
        }

        public void UpdateWorkPeriodVisuals(WorkPeriod period, Color skyCol, float lampBoost)
        {
            if (_cafeWindowSkyMat != null)
            {
                StageBuilderUtilities.SetMatColor(_cafeWindowSkyMat, Color.Lerp(skyCol, new Color(0.96f, 0.68f, 0.38f, 1f), 0.28f));
            }
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0)
            {
                for (int i = 0; i < _scenePracticalLights.Length; i++)
                {
                    Light l = _scenePracticalLights[i];
                    if (l == null) continue;
                    bool isWinBounce = (l.name ?? string.Empty).IndexOf("WindowBounce", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isWinBounce)
                    {
                        l.color = Color.Lerp(skyCol, new Color(1.0f, 0.78f, 0.54f), 0.35f);
                        l.intensity = period == WorkPeriod.Noon ? 1.05f : 0.75f;
                    }
                    else
                    {
                        l.intensity = (l.type == LightType.Spot ? 1.55f : 1.05f) * lampBoost;
                    }
                }
            }
            else if (_cafePendantLight != null)
            {
                _cafePendantLight.intensity = 1.05f * lampBoost;
            }
            if (_cafePendantGlowMat != null && _cafePendantGlowMat.HasProperty("_EmissionColor"))
            {
                _cafePendantGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.78f, 0.44f, 1f) * (1.85f * lampBoost));
            }
            if (_cafeCoveGlowMat != null && _cafeCoveGlowMat.HasProperty("_EmissionColor"))
            {
                float coveScale = period == WorkPeriod.Noon ? 0.24f : (period == WorkPeriod.Morning ? 0.42f : (period == WorkPeriod.Sunset ? 0.92f : 1.0f));
                _cafeCoveGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.82f, 0.48f, 1f) * (1.85f * coveScale));
            }
            if (_cafeStreetLampGlowMat != null && _cafeStreetLampGlowMat.HasProperty("_EmissionColor"))
            {
                float lampScale = period == WorkPeriod.Noon ? 0.10f : (period == WorkPeriod.Morning ? 0.22f : (period == WorkPeriod.Sunset ? 0.88f : 1.05f));
                _cafeStreetLampGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.80f, 0.42f, 1f) * (2.35f * lampScale));
            }
            if (_cafeBokehMats != null)
            {
                float bokehAlpha = period == WorkPeriod.Noon ? 0.35f : 0.85f;
                for (int i = 0; i < _cafeBokehMats.Length; i++)
                {
                    if (_cafeBokehMats[i] == null) continue;
                    Color c = (i % 2 == 0)
                        ? new Color(1.0f, 0.78f, 0.36f, bokehAlpha)
                        : new Color(0.98f, 0.62f, 0.42f, bokehAlpha);
                    StageBuilderUtilities.SetMatColor(_cafeBokehMats[i], c);
                }
            }
        }
    }
}
