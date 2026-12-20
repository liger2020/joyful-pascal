using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Builds and updates the Night Balcony standing/dance stage (dark stone/tile floor,
    /// sleek iron railing around z &lt;= -2.1 and side edges, string of warm fairy lights,
    /// brass/paper balcony lantern PointLight, and starry night city horizon with warm amber window accents).
    /// </summary>
    internal sealed class NightBalconyStageBuilder
    {
        private readonly List<UnityEngine.Object> _ownedAssets;
        private Light _balconyLanternLight;
        private Light[] _scenePracticalLights;
        private Material _skyMat;
        private Material _fairyGlowMat;
        private Material _lanternGlowMat;
        private Material _deckLedMat;
        private Material _coveGlowMat;
        private Material _exteriorWarmGlowMat;
        private Material _skylineMat;
        private Material[] _cityWindowMats;
        private Material[] _starMats;

        public NightBalconyStageBuilder(List<UnityEngine.Object> ownedAssets)
        {
            _ownedAssets = ownedAssets;
        }

        public void ClearRefs()
        {
            _balconyLanternLight = null;
            _scenePracticalLights = null;
            _skyMat = null;
            _fairyGlowMat = null;
            _lanternGlowMat = null;
            _deckLedMat = null;
            _coveGlowMat = null;
            _exteriorWarmGlowMat = null;
            _skylineMat = null;
            _cityWindowMats = null;
            _starMats = null;
        }

        public void BindExistingIfNeeded(GameObject nightBalconyRoot)
        {
            if (nightBalconyRoot == null) return;
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0) return;
            _scenePracticalLights = nightBalconyRoot.GetComponentsInChildren<Light>(true);
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0)
            {
                _balconyLanternLight = _scenePracticalLights[0];
            }
            MeshRenderer[] mrs = nightBalconyRoot.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                Material[] mats = mrs[i] != null ? mrs[i].sharedMaterials : null;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null) continue;
                    string mn = mat.name ?? string.Empty;
                    if (_fairyGlowMat == null && mn.IndexOf("FairyGlow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _fairyGlowMat = mat;
                    else if (_lanternGlowMat == null && mn.IndexOf("LanternGlow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _lanternGlowMat = mat;
                    else if (_deckLedMat == null && mn.IndexOf("DeckLed", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _deckLedMat = mat;
                    else if (_coveGlowMat == null && mn.IndexOf("CoveGlow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _coveGlowMat = mat;
                    else if (_exteriorWarmGlowMat == null && mn.IndexOf("ExteriorWarmGlow", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _exteriorWarmGlowMat = mat;
                    else if (_skylineMat == null && mn.IndexOf("Balcony_Skyline", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        _skylineMat = mat;
                }
            }
        }

        public GameObject EnsureBuilt(Transform parent, ref GameObject nightBalconyRoot, bool active)
        {
            if (nightBalconyRoot != null)
            {
                BindExistingIfNeeded(nightBalconyRoot);
                return nightBalconyRoot;
            }
            Transform existing = parent.Find("NightBalconyRoot");
            if (existing != null)
            {
                nightBalconyRoot = existing.gameObject;
                BindExistingIfNeeded(nightBalconyRoot);
                return nightBalconyRoot;
            }

            var root = new GameObject("NightBalconyRoot") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.SetParent(parent, false);
            StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, root);

            // Materials
            Material stoneFloorMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets, "BalconyStoneFloorMat",
                new Color(0.18f, 0.20f, 0.25f, 1f), new Color(0.10f, 0.11f, 0.15f, 1f), Color.black, 0.24f);
            Material tileSeamMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets, "BalconyTileSeamMat",
                new Color(0.11f, 0.12f, 0.16f, 1f), new Color(0.06f, 0.07f, 0.10f, 1f), Color.black, 0.12f);
            Material curbMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets, "BalconyStoneCurbMat",
                new Color(0.24f, 0.26f, 0.31f, 1f), new Color(0.14f, 0.15f, 0.19f, 1f), Color.black, 0.18f);
            Material ironMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets, "BalconyIronRailingMat",
                new Color(0.09f, 0.10f, 0.13f, 1f), new Color(0.04f, 0.05f, 0.07f, 1f), Color.black, 0.48f);
            Material brassMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets, "BalconyBrassMat",
                new Color(0.78f, 0.60f, 0.30f, 1f), new Color(0.46f, 0.34f, 0.16f, 1f), Color.black, 0.72f);
            _lanternGlowMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets, "BalconyLanternPaperMat",
                new Color(1.0f, 0.86f, 0.56f, 1f), new Color(0.90f, 0.66f, 0.34f, 1f), new Color(0.95f, 0.68f, 0.28f, 1f), 0.12f);
            _fairyGlowMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets, "BalconyFairyLightMat",
                new Color(1.0f, 0.84f, 0.48f, 1f), new Color(0.95f, 0.74f, 0.36f, 1f), new Color(1.15f, 0.84f, 0.38f, 1f), 0f, unlit: true);
            _skyMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets, "BalconyNightSkyMat",
                new Color(0.05f, 0.08f, 0.19f, 1f), new Color(0.03f, 0.05f, 0.13f, 1f), new Color(0.06f, 0.10f, 0.24f, 1f), 0f, unlit: true);
            Material citySilhouetteMat = StageBuilderUtilities.CreateStageMaterial(
                _ownedAssets, "BalconyCitySilhouetteMat",
                new Color(0.06f, 0.08f, 0.14f, 1f), new Color(0.03f, 0.04f, 0.09f, 1f), Color.black, 0.06f);

            // 1. Dark stone/tile balcony floor + perimeter curb
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyFloor", root.transform, new Vector3(0f, -0.02f, 0.0f), new Vector3(6.8f, 0.04f, 4.6f), stoneFloorMat);
            for (int ix = -2; ix <= 2; ix++)
            {
                StageBuilderUtilities.CreateStageBox(_ownedAssets, $"BalconyTileSeamX_{ix + 2}", root.transform, new Vector3(ix * 1.1f, 0.001f, 0.0f), new Vector3(0.02f, 0.002f, 4.5f), tileSeamMat);
            }
            for (int iz = -1; iz <= 1; iz++)
            {
                StageBuilderUtilities.CreateStageBox(_ownedAssets, $"BalconyTileSeamZ_{iz + 1}", root.transform, new Vector3(0f, 0.001f, iz * 1.1f), new Vector3(6.7f, 0.002f, 0.02f), tileSeamMat);
            }
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyBackCurb", root.transform, new Vector3(0f, 0.055f, -2.18f), new Vector3(6.7f, 0.11f, 0.16f), curbMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyLeftCurb", root.transform, new Vector3(-3.28f, 0.055f, 0.0f), new Vector3(0.16f, 0.11f, 4.5f), curbMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyRightCurb", root.transform, new Vector3(3.28f, 0.055f, 0.0f), new Vector3(0.16f, 0.11f, 4.5f), curbMat);

            // 2. Sleek dark iron railing + posts around z <= -2.1 and side edges
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyRailBackTop", root.transform, new Vector3(0f, 1.02f, -2.18f), new Vector3(6.60f, 0.045f, 0.055f), ironMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyRailBackMid", root.transform, new Vector3(0f, 0.56f, -2.18f), new Vector3(6.56f, 0.024f, 0.032f), ironMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyRailBackBot", root.transform, new Vector3(0f, 0.16f, -2.18f), new Vector3(6.56f, 0.024f, 0.032f), ironMat);

            for (int p = -6; p <= 6; p++)
            {
                float px = p * 0.52f;
                bool isMainPost = (p % 3) == 0;
                float w = isMainPost ? 0.048f : 0.022f;
                StageBuilderUtilities.CreateStageBox(_ownedAssets, $"BalconyRailBackPost_{p + 6}", root.transform, new Vector3(px, 0.57f, -2.18f), new Vector3(w, 0.92f, w), ironMat);
            }

            // Side railings (left & right)
            for (int side = -1; side <= 1; side += 2)
            {
                string sTag = side < 0 ? "L" : "R";
                float sx = side * 3.26f;
                StageBuilderUtilities.CreateStageBox(_ownedAssets, $"BalconyRailSideTop_{sTag}", root.transform, new Vector3(sx, 1.02f, -0.10f), new Vector3(0.055f, 0.045f, 4.20f), ironMat);
                StageBuilderUtilities.CreateStageBox(_ownedAssets, $"BalconyRailSideBot_{sTag}", root.transform, new Vector3(sx, 0.16f, -0.10f), new Vector3(0.032f, 0.024f, 4.16f), ironMat);
                for (int k = 0; k < 5; k++)
                {
                    float pz = Mathf.Lerp(-2.12f, 1.85f, k / 4f);
                    StageBuilderUtilities.CreateStageBox(_ownedAssets, $"BalconyRailSidePost_{sTag}_{k}", root.transform, new Vector3(sx, 0.57f, pz), new Vector3(0.030f, 0.92f, 0.030f), ironMat);
                }
            }

            // 3. Overhead pergola/rail wire + warm fairy lights string
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyPostLeftTall", root.transform, new Vector3(-2.65f, 1.45f, -2.16f), new Vector3(0.055f, 2.75f, 0.055f), ironMat);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyPostRightTall", root.transform, new Vector3(2.65f, 1.45f, -2.16f), new Vector3(0.055f, 2.75f, 0.055f), ironMat);
            const int fairyCount = 13;
            for (int i = 0; i < fairyCount; i++)
            {
                float u = i / (float)(fairyCount - 1);
                float fx = Mathf.Lerp(-2.55f, 2.55f, u);
                float sag = 0.28f * (1f - Mathf.Pow(2f * u - 1f, 2f));
                float fy = 2.66f - sag;
                StageBuilderUtilities.CreateStagePrimitive(_ownedAssets, PrimitiveType.Sphere, $"BalconyFairyBulb_{i}", root.transform, new Vector3(fx, fy, -2.14f), new Vector3(0.055f, 0.055f, 0.055f), _fairyGlowMat, receiveShadows: false);
                if (i < fairyCount - 1)
                {
                    float uNext = (i + 1) / (float)(fairyCount - 1);
                    float nx = Mathf.Lerp(-2.55f, 2.55f, uNext);
                    float ny = 2.66f - 0.28f * (1f - Mathf.Pow(2f * uNext - 1f, 2f));
                    Vector3 mid = new Vector3((fx + nx) * 0.5f, (fy + ny) * 0.5f, -2.14f);
                    float segLen = Vector2.Distance(new Vector2(fx, fy), new Vector2(nx, ny));
                    float ang = Mathf.Atan2(ny - fy, nx - fx) * Mathf.Rad2Deg;
                    StageBuilderUtilities.CreateStageBox(_ownedAssets, $"BalconyFairyWire_{i}", root.transform, mid, new Vector3(segLen, 0.010f, 0.010f), ironMat, new Vector3(0f, 0f, ang));
                }
            }

            // 4. Brass/paper balcony lantern + PointLight on left corner post
            Vector3 lanternAnchor = new Vector3(-2.12f, 1.06f, -2.06f);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyLanternStand", root.transform, lanternAnchor + new Vector3(0f, 0.015f, 0f), new Vector3(0.18f, 0.03f, 0.18f), brassMat);
            StageBuilderUtilities.CreateStagePrimitive(_ownedAssets, PrimitiveType.Cylinder, "BalconyLanternBody", root.transform, lanternAnchor + new Vector3(0f, 0.15f, 0f), new Vector3(0.14f, 0.11f, 0.14f), _lanternGlowMat, receiveShadows: false);
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyLanternCap", root.transform, lanternAnchor + new Vector3(0f, 0.27f, 0f), new Vector3(0.17f, 0.025f, 0.17f), brassMat);

            var lanternLightGo = new GameObject("NightBalconyLanternLight") { hideFlags = HideFlags.HideAndDontSave };
            lanternLightGo.transform.SetParent(root.transform, false);
            lanternLightGo.transform.localPosition = lanternAnchor + new Vector3(0.10f, 0.24f, 0.22f);
            _balconyLanternLight = lanternLightGo.AddComponent<Light>();
            _balconyLanternLight.type = LightType.Point;
            _balconyLanternLight.color = new Color(1.0f, 0.78f, 0.42f);
            _balconyLanternLight.intensity = 1.45f;
            _balconyLanternLight.range = 6.0f;
            _balconyLanternLight.shadows = LightShadows.None;
            StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, lanternLightGo);

            // 5. Moody starry night sky & city horizon backdrop + warm amber window accents
            StageBuilderUtilities.CreateStageBox(_ownedAssets, "BalconyNightSkyBackdrop", root.transform, new Vector3(0f, 2.6f, -7.2f), new Vector3(16.0f, 9.0f, 0.10f), _skyMat);

            _starMats = new Material[10];
            for (int s = 0; s < 10; s++)
            {
                Color starCol = (s % 3 == 0) ? new Color(0.82f, 0.92f, 1.0f, 0.9f) : new Color(1.0f, 0.95f, 0.80f, 0.9f);
                _starMats[s] = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, $"BalconyStarMat_{s}", starCol, starCol, starCol * 1.1f, 0f, unlit: true);
                float sx = Mathf.Lerp(-5.2f, 5.2f, ((s * 37) % 10) / 9f);
                float sy = 2.65f + ((s * 19) % 7) * 0.36f;
                float sz = -7.05f;
                float size = 0.035f + (s % 3) * 0.014f;
                StageBuilderUtilities.CreateStagePrimitive(_ownedAssets, PrimitiveType.Sphere, $"BalconyStar_{s}", root.transform, new Vector3(sx, sy, sz), new Vector3(size, size, 0.02f), _starMats[s], receiveShadows: false);
            }

            (float cx, float w, float h, float z)[] buildings =
            {
                (-4.8f, 1.25f, 2.75f, -5.8f),
                (-3.4f, 1.15f, 3.45f, -6.1f),
                (-2.0f, 1.30f, 2.40f, -5.6f),
                (-0.6f, 1.20f, 3.15f, -6.2f),
                (0.85f, 1.35f, 2.65f, -5.7f),
                (2.25f, 1.15f, 3.60f, -6.0f),
                (3.65f, 1.25f, 2.80f, -5.8f),
                (5.00f, 1.30f, 3.20f, -6.1f),
            };
            _cityWindowMats = new Material[buildings.Length];
            for (int b = 0; b < buildings.Length; b++)
            {
                var (bx, bw, bh, bz) = buildings[b];
                StageBuilderUtilities.CreateStageBox(_ownedAssets, $"BalconySkylineTower_{b}", root.transform, new Vector3(bx, bh * 0.5f - 0.5f, bz), new Vector3(bw, bh, 0.25f), citySilhouetteMat);
                Color winCol = (b % 2 == 0) ? new Color(1.0f, 0.76f, 0.36f, 1f) : new Color(0.95f, 0.64f, 0.30f, 1f);
                _cityWindowMats[b] = StageBuilderUtilities.CreateStageMaterial(_ownedAssets, $"BalconyCityWinMat_{b}", winCol, winCol, winCol * 0.9f, 0f, unlit: true);
                for (int wy = 0; wy < 3; wy++)
                {
                    float wPosY = 0.65f + wy * 0.52f;
                    if (wPosY > bh - 0.7f) continue;
                    float wxOff = ((b + wy) % 2 == 0 ? -0.22f : 0.20f) * bw;
                    StageBuilderUtilities.CreateStageBox(_ownedAssets, $"BalconyCityWin_{b}_{wy}", root.transform, new Vector3(bx + wxOff, wPosY, bz + 0.14f), new Vector3(0.22f, 0.12f, 0.02f), _cityWindowMats[b]);
                }
            }

            nightBalconyRoot = root;
            nightBalconyRoot.SetActive(active);
            return nightBalconyRoot;
        }

        public void ApplyMood(string lowerMood, Color lampCol)
        {
            float scale = lowerMood.Contains("daylight") ? 0.55f : 1.25f;
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0)
            {
                for (int i = 0; i < _scenePracticalLights.Length; i++)
                {
                    Light l = _scenePracticalLights[i];
                    if (l == null) continue;
                    bool isMoon = (l.name ?? string.Empty).IndexOf("Moon", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    l.color = isMoon
                        ? (lowerMood.Contains("sunset") ? new Color(1.0f, 0.64f, 0.42f) : new Color(0.56f, 0.74f, 1.0f))
                        : Color.Lerp(lampCol, new Color(1.0f, 0.78f, 0.42f), 0.45f);
                    l.intensity = isMoon ? 1.35f : (l.name.Contains("Lantern") ? 1.40f : 1.05f) * scale;
                }
            }
            else if (_balconyLanternLight != null)
            {
                _balconyLanternLight.color = Color.Lerp(lampCol, new Color(1.0f, 0.76f, 0.38f), 0.45f);
                _balconyLanternLight.intensity = lowerMood.Contains("daylight") ? 0.65f : 1.50f;
            }
            if (_skyMat != null)
            {
                Color sky = lowerMood.Contains("sunset")
                    ? new Color(0.38f, 0.20f, 0.28f, 1f)
                    : (lowerMood.Contains("daylight")
                        ? new Color(0.32f, 0.50f, 0.76f, 1f)
                        : (lowerMood.Contains("midnight") || lowerMood.Contains("neon")
                            ? new Color(0.04f, 0.06f, 0.20f, 1f)
                            : new Color(0.05f, 0.08f, 0.19f, 1f)));
                StageBuilderUtilities.SetMatColor(_skyMat, sky);
            }
            if (_fairyGlowMat != null)
            {
                Color fairy = Color.Lerp(lampCol, new Color(1.0f, 0.84f, 0.46f), 0.5f);
                if (_fairyGlowMat.HasProperty("_EmissionColor")) _fairyGlowMat.SetColor("_EmissionColor", fairy * (2.4f * scale));
                else StageBuilderUtilities.SetMatColor(_fairyGlowMat, fairy * 1.15f);
            }
            float accentScale = lowerMood.Contains("daylight") ? 0.18f : 1.0f;
            if (_deckLedMat != null && _deckLedMat.HasProperty("_EmissionColor"))
                _deckLedMat.SetColor("_EmissionColor", new Color(0.45f, 0.82f, 1.0f, 1f) * (1.6f * accentScale));
            if (_coveGlowMat != null && _coveGlowMat.HasProperty("_EmissionColor"))
                _coveGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.82f, 0.48f, 1f) * (1.85f * (lowerMood.Contains("daylight") ? 0.28f : 1.0f)));
            if (_exteriorWarmGlowMat != null && _exteriorWarmGlowMat.HasProperty("_EmissionColor"))
                _exteriorWarmGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.80f, 0.44f, 1f) * (1.45f * accentScale));
        }

        public void UpdateWorkPeriodVisuals(WorkPeriod period, Color skyCol, float lampBoost)
        {
            if (_skyMat != null)
            {
                Color nightTinted = Color.Lerp(skyCol, new Color(0.06f, 0.09f, 0.22f, 1f), period == WorkPeriod.Night ? 0.75f : 0.22f);
                StageBuilderUtilities.SetMatColor(_skyMat, nightTinted);
            }
            if (_scenePracticalLights != null && _scenePracticalLights.Length > 0)
            {
                for (int i = 0; i < _scenePracticalLights.Length; i++)
                {
                    Light l = _scenePracticalLights[i];
                    if (l == null) continue;
                    bool isMoon = (l.name ?? string.Empty).IndexOf("Moon", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isMoon)
                    {
                        l.color = period == WorkPeriod.Sunset ? new Color(1.0f, 0.66f, 0.42f) : new Color(0.56f, 0.74f, 1.0f);
                        l.intensity = period == WorkPeriod.Noon ? 0.85f : 1.35f;
                    }
                    else
                    {
                        l.intensity = (l.name.Contains("Lantern") ? 1.25f : 0.95f) * lampBoost;
                    }
                }
            }
            else if (_balconyLanternLight != null)
            {
                _balconyLanternLight.intensity = 1.15f * lampBoost;
            }
            if (_fairyGlowMat != null)
            {
                float glowScale = period == WorkPeriod.Noon ? 0.45f : (period == WorkPeriod.Morning ? 0.65f : 1.35f);
                if (_fairyGlowMat.HasProperty("_EmissionColor"))
                    _fairyGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.82f, 0.48f, 1f) * (2.2f * glowScale));
                else
                    StageBuilderUtilities.SetMatColor(_fairyGlowMat, new Color(1.0f, 0.82f, 0.44f, 1f) * glowScale);
            }
            if (_lanternGlowMat != null)
            {
                float lGlow = period == WorkPeriod.Noon ? 0.25f : (period == WorkPeriod.Morning ? 0.45f : 1.15f);
                if (_lanternGlowMat.HasProperty("_EmissionColor"))
                    _lanternGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.74f, 0.36f, 1f) * (2.0f * lGlow));
                else
                    StageBuilderUtilities.SetMatColor(_lanternGlowMat, new Color(1.0f, 0.76f, 0.38f, 1f) * lGlow);
            }
            float nightAccentScale = period == WorkPeriod.Noon ? 0.12f : (period == WorkPeriod.Morning ? 0.24f : (period == WorkPeriod.Sunset ? 0.82f : 1.0f));
            if (_deckLedMat != null && _deckLedMat.HasProperty("_EmissionColor"))
            {
                _deckLedMat.SetColor("_EmissionColor", new Color(0.45f, 0.82f, 1.0f, 1f) * (1.6f * nightAccentScale));
            }
            if (_coveGlowMat != null && _coveGlowMat.HasProperty("_EmissionColor"))
            {
                float coveScale = period == WorkPeriod.Noon ? 0.22f : (period == WorkPeriod.Morning ? 0.40f : (period == WorkPeriod.Sunset ? 0.90f : 1.0f));
                _coveGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.82f, 0.48f, 1f) * (1.85f * coveScale));
            }
            if (_exteriorWarmGlowMat != null && _exteriorWarmGlowMat.HasProperty("_EmissionColor"))
            {
                _exteriorWarmGlowMat.SetColor("_EmissionColor", new Color(1.0f, 0.80f, 0.44f, 1f) * (1.45f * nightAccentScale));
            }
            if (_skylineMat != null && _skylineMat.HasProperty("_EmissionColor"))
            {
                bool isPaintedVista = _skylineMat.HasProperty("_VistaMode") && _skylineMat.GetFloat("_VistaMode") > 0.5f;
                if (!isPaintedVista)
                {
                    float winScale = period == WorkPeriod.Noon ? 0.22f : (period == WorkPeriod.Morning ? 0.42f : 1.35f);
                    _skylineMat.SetColor("_EmissionColor", new Color(0.95f, 0.88f, 0.76f, 1f) * winScale);
                }
            }
            if (_cityWindowMats != null)
            {
                float winScale = period == WorkPeriod.Noon ? 0.25f : (period == WorkPeriod.Morning ? 0.45f : 1.0f);
                for (int i = 0; i < _cityWindowMats.Length; i++)
                {
                    if (_cityWindowMats[i] == null) continue;
                    Color wCol = (i % 2 == 0) ? new Color(1.0f, 0.76f, 0.36f, 1f) : new Color(0.95f, 0.64f, 0.30f, 1f);
                    StageBuilderUtilities.SetMatColor(_cityWindowMats[i], wCol * winScale);
                }
            }
        }
    }
}
