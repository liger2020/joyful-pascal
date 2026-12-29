using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Builds and manages the 3D Gaussian Splatting stage ("GaussianSplatRoomRoot") following
    /// the NightBalconyStageBuilder pattern (HideFlags.HideAndDontSave, procedural Cozy Alcove
    /// fallback on initial build, runtime .splat/.ply file hot-load, mood &amp; work-period updates).
    /// </summary>
    internal sealed class GaussianSplatStageBuilder
    {
        private readonly List<UnityEngine.Object> _ownedAssets;
        private GaussianSplatRenderer _renderer;
        private Light _accentLight;
        private GaussianSplatAsset _activeAsset;
        private float _exposure = 1.0f;
        private float _scale = 1.0f;
        private string _lastLoadError = string.Empty;

        public GaussianSplatStageBuilder(List<UnityEngine.Object> ownedAssets)
        {
            _ownedAssets = ownedAssets;
        }

        public GaussianSplatRenderer Renderer => _renderer;
        public GaussianSplatAsset ActiveAsset => _activeAsset;
        public float Exposure => _exposure;
        public float Scale => _scale;
        public string LastLoadError => _lastLoadError;

        public void ClearRefs()
        {
            _renderer = null;
            _accentLight = null;
            _activeAsset = null;
        }

        public GameObject EnsureBuilt(Transform parent, ref GameObject gaussianSplatRoomRoot, bool active)
        {
            if (gaussianSplatRoomRoot != null)
            {
                if (_renderer == null) _renderer = gaussianSplatRoomRoot.GetComponent<GaussianSplatRenderer>();
                if (_accentLight == null) _accentLight = gaussianSplatRoomRoot.GetComponentInChildren<Light>(true);
                return gaussianSplatRoomRoot;
            }

            Transform existing = parent.Find("GaussianSplatRoomRoot");
            if (existing != null)
            {
                gaussianSplatRoomRoot = existing.gameObject;
                _renderer = gaussianSplatRoomRoot.GetComponent<GaussianSplatRenderer>()
                    ?? gaussianSplatRoomRoot.AddComponent<GaussianSplatRenderer>();
                _accentLight = gaussianSplatRoomRoot.GetComponentInChildren<Light>(true);
                if (_renderer.SplatCount == 0)
                {
                    LoadFallbackSplats();
                }
                else
                {
                    _activeAsset = _renderer.ActiveAsset;
                }
                return gaussianSplatRoomRoot;
            }

            var root = new GameObject("GaussianSplatRoomRoot") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.SetParent(parent, false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;
            StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, root);

            _renderer = root.AddComponent<GaussianSplatRenderer>();
            _renderer.SetExposure(_exposure);
            _renderer.SetScale(_scale);

            var accentLightGo = new GameObject("GaussianSplatAccentLight") { hideFlags = HideFlags.HideAndDontSave };
            accentLightGo.transform.SetParent(root.transform, false);
            accentLightGo.transform.localPosition = new Vector3(0.0f, 2.25f, -1.55f);
            _accentLight = accentLightGo.AddComponent<Light>();
            _accentLight.type = LightType.Point;
            _accentLight.color = new Color(1.0f, 0.84f, 0.58f, 1f);
            _accentLight.intensity = 1.25f;
            _accentLight.range = 6.5f;
            _accentLight.shadows = LightShadows.None;
            StageBuilderUtilities.RegisterOwnedAsset(_ownedAssets, accentLightGo);

            LoadFallbackSplats();

            gaussianSplatRoomRoot = root;
            gaussianSplatRoomRoot.SetActive(active);
            return gaussianSplatRoomRoot;
        }

        public void LoadFallbackSplats(int count = 1600)
        {
            GaussianSplatAsset fallback = GaussianSplatParser.GenerateCozyAlcoveFallbackSplats(count);
            ApplyLoadedAsset(fallback);
        }

        public bool LoadFromFile(string path, out string error)
        {
            int vramCap = GaussianSplatParser.ResolveDesktopVramSplatCap();
            if (!GaussianSplatParser.TryLoadFromFile(path, out GaussianSplatAsset parsed, out error, vramCap))
            {
                _lastLoadError = error;
                return false;
            }

            _lastLoadError = string.Empty;
            ApplyLoadedAsset(parsed);
            return true;
        }

        public bool LoadAsset(GaussianSplatAsset asset)
        {
            if (asset == null || asset.Splats == null || asset.Splats.Length == 0)
            {
                return false;
            }
            _lastLoadError = string.Empty;
            ApplyLoadedAsset(asset);
            return true;
        }

        public void SetExposure(float exposure)
        {
            _exposure = (!float.IsNaN(exposure) && !float.IsInfinity(exposure))
                ? Mathf.Clamp(exposure, 0.1f, 4.0f)
                : 1.0f;
            _renderer?.SetExposure(_exposure);
        }

        public void SetScale(float scale)
        {
            _scale = (!float.IsNaN(scale) && !float.IsInfinity(scale))
                ? Mathf.Clamp(scale, 0.1f, 3.0f)
                : 1.0f;
            _renderer?.SetScale(_scale);
        }

        public void ApplyMood(string lowerMood, Color lampCol)
        {
            if (_renderer != null)
            {
                Color tint;
                if (lowerMood.Contains("daylight"))
                {
                    tint = new Color(1.06f, 1.04f, 0.98f, 1f);
                }
                else if (lowerMood.Contains("sunset"))
                {
                    tint = new Color(1.08f, 0.92f, 0.84f, 1f);
                }
                else if (lowerMood.Contains("midnight") || lowerMood.Contains("neon"))
                {
                    tint = new Color(0.86f, 0.90f, 1.12f, 1f);
                }
                else
                {
                    tint = Color.white;
                }
                _renderer.SetMoodTint(tint);
            }

            if (_accentLight != null)
            {
                Color baseKey = _activeAsset != null ? _activeAsset.KeyTint : new Color(1.0f, 0.84f, 0.58f, 1f);
                _accentLight.color = Color.Lerp(baseKey, lampCol, 0.35f);
                _accentLight.intensity = lowerMood.Contains("daylight") ? 0.75f : 1.25f;
            }
        }

        public void UpdateWorkPeriodVisuals(WorkPeriod period, Color skyCol, float lampBoost)
        {
            if (_accentLight != null)
            {
                Color baseKey = _activeAsset != null ? _activeAsset.KeyTint : new Color(1.0f, 0.84f, 0.58f, 1f);
                _accentLight.color = Color.Lerp(baseKey, skyCol, period == WorkPeriod.Noon ? 0.28f : 0.14f);
                _accentLight.intensity = 1.05f * Mathf.Clamp(lampBoost, 0.4f, 1.5f);
            }
        }

        private void ApplyLoadedAsset(GaussianSplatAsset asset)
        {
            _activeAsset = asset;
            if (_renderer != null)
            {
                _renderer.LoadSplats(asset);
                _renderer.SetExposure(_exposure);
                _renderer.SetScale(_scale);
            }
            if (_accentLight != null && asset != null)
            {
                _accentLight.color = Color.Lerp(asset.KeyTint, Color.white, 0.25f);
            }
        }
    }
}
