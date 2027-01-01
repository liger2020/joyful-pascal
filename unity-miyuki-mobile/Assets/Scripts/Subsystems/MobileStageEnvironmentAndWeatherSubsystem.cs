using System;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Scripting;

namespace JoyfulPascal.Mobile
{
    /// <summary>
    /// Owns room stages, weather/mood weather particles, Lumen Mirror SH3 probe grid,
    /// directional lighting &amp; studio backdrop, Reality Lock tint, Sleep Sanctuary state,
    /// and LookDev shader-lab profile routing for MiyukiMobileBootstrap.
    /// </summary>
    internal sealed class MobileStageEnvironmentAndWeatherSubsystem
    {
        private static readonly int RoomRealismBlendId = Shader.PropertyToID("_MiyukiRoomRealismBlend");
        private static readonly int RampTimeBlendId = Shader.PropertyToID("_MiyukiRampTimeBlend");

        [Serializable]
        [Preserve]
        private sealed class MobileSleepSanctuaryPayload
        {
            public bool active;
            public float breathRateHz;
            public float tintR = 1f;
            public float tintG = 1f;
            public float tintB = 1f;
            public bool warmthActive;
            public string stage = "Inactive";
        }

        [Serializable]
        [Preserve]
        private sealed class MobileLumenConfigPayload
        {
            public string tier = "Auto";
            public bool enabled = true;
        }

        [Serializable]
        [Preserve]
        private sealed class MobileMoodWeatherPayload
        {
            public string preset = "SereneClear";
            public string weather = "Clear";
            public float density = 0.35f;
            public float tintR = 1f;
            public float tintG = 1f;
            public float tintB = 1f;
            public bool active = false;
        }

        [Serializable]
        [Preserve]
        private sealed class MobileRealityLockPayload
        {
            public bool active;
            public float r = 1f;
            public float g = 1f;
            public float b = 1f;
            public float weight = 0f;
        }

        private readonly MiyukiMobileBootstrap _host;

        private Material _backdropMat;
        private GameObject _backdropDome;
        private MiyukiSh3ProbeGridController _sh3ProbeGrid;
        private ParticleSystem _mobileWeatherParticles;
        private Material _mobileWeatherParticleMat;

        private string _environmentPreset = "Studio Dark";
        private string _workPeriod = "Auto";
        private string _roomStage = "Cozy Study Desk";

        private WeatherPreset _manualWeatherPreset = WeatherPreset.Clear;
        private WeatherPreset _activeWeatherPreset = WeatherPreset.Clear;
        private bool _moodWeatherActive;
        private Color _moodWeatherTint = Color.white;
        private float _mobileWeatherDensity01 = 1.0f;

        private bool _sleepSanctuaryActive;
        private float _sleepBreathRateHz;
        private float _sleepBreathPhaseRad;
        private bool _sleepWarmthActive;
        private Color _sleepWarmthTint = Color.white;

        private float _arLightLux = 0.5f;
        private Color _arLightTint = Color.white;

        public MobileStageEnvironmentAndWeatherSubsystem(MiyukiMobileBootstrap host)
        {
            _host = host;
        }

        internal string EnvironmentPreset => _environmentPreset;
        internal string RoomStage => _roomStage;

        internal void EnsureRigAndCamera()
        {
            if (_host.MainCamera == null)
            {
                _host.MainCamera = Camera.main;
            }
            if (_host.MainCamera == null)
            {
                var camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                _host.MainCamera = camGo.AddComponent<Camera>();
                camGo.AddComponent<UniversalAdditionalCameraData>();
            }
            _host.MainCamera.fieldOfView = 30f;
            _host.MainCamera.nearClipPlane = 0.08f;
            _host.MainCamera.farClipPlane = 45f;
            _host.MainCamera.allowHDR = true;
            _host.MainCamera.allowMSAA = true;

            var camData = _host.MainCamera.GetUniversalAdditionalCameraData();
            if (camData != null)
            {
                camData.renderPostProcessing = true;
                camData.antialiasing = AntialiasingMode.None;
            }

            if (_host.KeyLight == null)
            {
                _host.KeyLight = CreateDirectionalLight("KeyLight", Quaternion.Euler(28f, -148f, 0f), new Color(1.0f, 0.96f, 0.92f), 1.35f, LightShadows.Soft);
            }
            if (_host.FillLight == null)
            {
                _host.FillLight = CreateDirectionalLight("FillLight", Quaternion.Euler(14f, 128f, 0f), new Color(0.84f, 0.90f, 1.0f), 0.45f, LightShadows.None);
            }
            if (_host.RimLight == null)
            {
                _host.RimLight = CreateDirectionalLight("RimLight", Quaternion.Euler(18f, 22f, 0f), new Color(0.95f, 0.88f, 1.0f), 0.62f, LightShadows.None);
            }

            if (_host.StageRoot == null)
            {
                _host.StageRoot = new GameObject("MobileStageRoot");
                BuildMinimalStudioBackdrop(_host.StageRoot.transform);
            }
        }

        private static Light CreateDirectionalLight(string name, Quaternion rot, Color color, float intensity, LightShadows shadows)
        {
            var go = new GameObject(name);
            go.transform.rotation = rot;
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.shadows = shadows;
            light.shadowStrength = 0.45f;
            return light;
        }

        private void BuildMinimalStudioBackdrop(Transform parent)
        {
            Shader backdropShader = Shader.Find("JoyfulPascal/AnimeStudioBackdrop") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (backdropShader == null) return;

            _backdropDome = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _backdropDome.name = "StudioBackdropQuad";
            _backdropDome.transform.SetParent(parent, false);
            _backdropDome.transform.position = new Vector3(0f, 1.2f, -3.5f);
            _backdropDome.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            _backdropDome.transform.localScale = new Vector3(12f, 10f, 1f);
            var col = _backdropDome.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);

            _backdropMat = new Material(backdropShader);
            var mr = _backdropDome.GetComponent<MeshRenderer>();
            mr.sharedMaterial = _backdropMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        internal MiyukiSh3ProbeGridController EnsureSh3ProbeGrid()
        {
            if (_sh3ProbeGrid == null)
            {
                _sh3ProbeGrid = _host.GetComponent<MiyukiSh3ProbeGridController>();
                if (_sh3ProbeGrid == null)
                {
                    _sh3ProbeGrid = _host.gameObject.AddComponent<MiyukiSh3ProbeGridController>();
                }
                _sh3ProbeGrid.ConfigureDependencies(null, null, null, _host.KeyLight);
                _sh3ProbeGrid.SetThermalPerformanceTier(_host.PerformanceTier);
            }
            return _sh3ProbeGrid;
        }

        internal void SetRoomStage(string stage)
        {
            _roomStage = string.IsNullOrWhiteSpace(stage) ? "Cozy Study Desk" : stage.Trim();
            _host.Wardrobe.UpdateMobileStageColliderPlacement();
        }

        internal void SetRoomRealismBlend(float blend01)
        {
            Shader.SetGlobalFloat(RoomRealismBlendId, Mathf.Clamp01(blend01));
        }

        internal void SetWorkPeriod(string period)
        {
            _workPeriod = string.IsNullOrWhiteSpace(period) ? "Auto" : period.Trim();
            UpdateAnimeRampTimeBlend();
        }

        internal void SetWeatherPreset(string presetName)
        {
            _manualWeatherPreset = MiyukiEnvironmentDirector.ParseWeatherPreset(presetName);
            _moodWeatherActive = false;
            _moodWeatherTint = Color.white;
            _activeWeatherPreset = _manualWeatherPreset;
            _mobileWeatherDensity01 = 1.0f;
            EnsureSh3ProbeGrid()?.SetExternalBounceTint(Color.white, 0f);
            SyncMobileWeatherParticles();
        }

        internal void SetMoodWeatherStateJson(string stateJson)
        {
            var payload = new MobileMoodWeatherPayload();
            if (!string.IsNullOrWhiteSpace(stateJson))
            {
                try { payload = JsonUtility.FromJson<MobileMoodWeatherPayload>(stateJson) ?? payload; }
                catch (Exception) { payload = new MobileMoodWeatherPayload(); }
            }

            if (!payload.active)
            {
                _moodWeatherActive = false;
                _moodWeatherTint = Color.white;
                _activeWeatherPreset = _manualWeatherPreset;
                _mobileWeatherDensity01 = 1.0f;
                ApplyMobileCombinedBounceTint();
                SyncMobileWeatherParticles();
                return;
            }

            _moodWeatherActive = true;
            _activeWeatherPreset = MiyukiEnvironmentDirector.ParseWeatherPreset(payload.weather);
            _mobileWeatherDensity01 = Mathf.Clamp01(payload.density);
            _moodWeatherTint = LumenMirrorLightMath.ClampExternalBounceTint(new Color(
                float.IsFinite(payload.tintR) ? payload.tintR : 1f,
                float.IsFinite(payload.tintG) ? payload.tintG : 1f,
                float.IsFinite(payload.tintB) ? payload.tintB : 1f,
                1f));
            ApplyMobileCombinedBounceTint();
            SyncMobileWeatherParticles();
        }

        internal void SetSleepSanctuaryStateJson(string stateJson)
        {
            var payload = new MobileSleepSanctuaryPayload();
            if (!string.IsNullOrWhiteSpace(stateJson))
            {
                try { payload = JsonUtility.FromJson<MobileSleepSanctuaryPayload>(stateJson) ?? payload; }
                catch (Exception) { payload = new MobileSleepSanctuaryPayload(); }
            }
            if (!payload.active)
            {
                ClearSleepSanctuaryState();
                return;
            }
            _sleepSanctuaryActive = true;
            _sleepBreathRateHz = (!float.IsFinite(payload.breathRateHz) || payload.breathRateHz <= 0f)
                ? 0.0917f
                : Mathf.Clamp(payload.breathRateHz, 0.05f, 0.40f);
            _sleepWarmthActive = payload.warmthActive;
            if (_sleepWarmthActive)
            {
                float r = float.IsFinite(payload.tintR) ? Mathf.Clamp(payload.tintR, 0.82f, 1.18f) : 1f;
                float g = float.IsFinite(payload.tintG) ? Mathf.Clamp(payload.tintG, 0.82f, 1.18f) : 1f;
                float b = float.IsFinite(payload.tintB) ? Mathf.Clamp(payload.tintB, 0.82f, 1.18f) : 1f;
                _sleepWarmthTint = LumenMirrorLightMath.ClampExternalBounceTint(new Color(r, g, b, 1f));
            }
            else
            {
                _sleepWarmthTint = Color.white;
            }
            ApplyMobileCombinedBounceTint();
        }

        internal void ClearSleepSanctuaryState()
        {
            _sleepSanctuaryActive = false;
            _sleepBreathRateHz = 0f;
            _sleepBreathPhaseRad = 0f;
            _sleepWarmthActive = false;
            _sleepWarmthTint = Color.white;
            ApplyMobileCombinedBounceTint();
        }

        internal float ComputeChestBreathDegrees(float dt, float timeSec, float livelinessScale)
        {
            if (_sleepSanctuaryActive && _sleepBreathRateHz > 0f)
            {
                _sleepBreathPhaseRad += (2f * Mathf.PI * _sleepBreathRateHz) * Mathf.Clamp(dt, 0f, 0.1f);
                if (_sleepBreathPhaseRad >= Mathf.PI * 2f) _sleepBreathPhaseRad %= (Mathf.PI * 2f);
                return Mathf.Sin(_sleepBreathPhaseRad) * 1.45f * livelinessScale;
            }
            return Mathf.Sin(timeSec * 1.45f) * 1.35f * livelinessScale;
        }

        private void ApplyMobileCombinedBounceTint()
        {
            if (_host.ArWalkAndDepth.ArPassthrough || (!_moodWeatherActive && !_sleepWarmthActive))
            {
                EnsureSh3ProbeGrid()?.SetExternalBounceTint(Color.white, 0f);
                return;
            }
            // If MoodWeather already carries the coordinated warmth tint, avoid double-multiplying;
            // apply standalone Sleep Sanctuary warmth cleanly when MoodWeather is inactive.
            Color effective = _moodWeatherActive ? _moodWeatherTint : _sleepWarmthTint;
            EnsureSh3ProbeGrid()?.SetExternalBounceTint(LumenMirrorLightMath.ClampExternalBounceTint(effective), 0.72f);
        }

        internal void SyncMobileWeatherParticles()
        {
            bool showWeather = !_host.ArWalkAndDepth.ArPassthrough &&
                               _activeWeatherPreset != WeatherPreset.Clear &&
                               _mobileWeatherDensity01 > 0.02f;
            if (!showWeather)
            {
                if (_mobileWeatherParticles != null)
                {
                    _mobileWeatherParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    _mobileWeatherParticles.gameObject.SetActive(false);
                }
                return;
            }

            if (_mobileWeatherParticles == null)
            {
                var go = new GameObject("MiyukiMobileWeatherParticles");
                go.transform.SetParent(_host.transform, false);
                go.transform.localPosition = new Vector3(0f, 2.6f, -1.2f);
                _mobileWeatherParticles = go.AddComponent<ParticleSystem>();
                var main = _mobileWeatherParticles.main;
                main.loop = true;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 180;
                var shape = _mobileWeatherParticles.shape;
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(3.4f, 0.4f, 1.8f);
                var rend = go.GetComponent<ParticleSystemRenderer>();
                Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                if (s != null)
                {
                    _mobileWeatherParticleMat = new Material(s);
                    rend.sharedMaterial = _mobileWeatherParticleMat;
                }
            }

            _mobileWeatherParticles.gameObject.SetActive(true);
            // Avoid double thermal scaling: when _moodWeatherActive is true, payload.density already incorporates thermal scaling
            float thermalMul = _moodWeatherActive ? 1.0f : MoodWeatherSolver.GetThermalDensityMultiplier(_host.PerformanceTier);
            float rate = Mathf.Clamp(72f * _mobileWeatherDensity01 * thermalMul, 4f, 110f);
            var m = _mobileWeatherParticles.main;
            var em = _mobileWeatherParticles.emission;
            em.rateOverTime = rate;

            switch (_activeWeatherPreset)
            {
                case WeatherPreset.LightRain:
                    m.startLifetime = 1.4f;
                    m.startSpeed = 3.2f;
                    m.startSize = 0.022f;
                    m.startColor = new Color(0.74f, 0.86f, 1.0f, 0.65f);
                    m.gravityModifier = 0.65f;
                    break;
                case WeatherPreset.Snowflakes:
                    m.startLifetime = 4.2f;
                    m.startSpeed = 0.35f;
                    m.startSize = 0.032f;
                    m.startColor = new Color(0.95f, 0.98f, 1.0f, 0.78f);
                    m.gravityModifier = 0.06f;
                    break;
                case WeatherPreset.CherryBlossoms:
                    m.startLifetime = 4.0f;
                    m.startSpeed = 0.45f;
                    m.startSize = 0.040f;
                    m.startColor = new Color(1.0f, 0.78f, 0.88f, 0.82f);
                    m.gravityModifier = 0.05f;
                    break;
                case WeatherPreset.ShootingStars:
                    m.startLifetime = 1.8f;
                    m.startSpeed = 2.6f;
                    m.startSize = 0.026f;
                    m.startColor = new Color(0.86f, 0.92f, 1.0f, 0.85f);
                    m.gravityModifier = 0.02f;
                    break;
                default:
                    m.startLifetime = 2.2f;
                    m.startSpeed = 1.2f;
                    m.startSize = 0.034f;
                    m.startColor = new Color(1.0f, 0.88f, 0.62f, 0.85f);
                    m.gravityModifier = 0.08f;
                    break;
            }

            if (!_mobileWeatherParticles.isPlaying)
            {
                _mobileWeatherParticles.Play();
            }
        }

        internal void SetLumenMirrorConfigJson(string configJson)
        {
            var cfg = new MobileLumenConfigPayload();
            if (!string.IsNullOrWhiteSpace(configJson))
            {
                try { cfg = JsonUtility.FromJson<MobileLumenConfigPayload>(configJson) ?? cfg; }
                catch (Exception) { cfg = new MobileLumenConfigPayload(); }
            }
            string effectiveTier = cfg.enabled ? cfg.tier : "EcoOff";
            _host.ActiveLookDevProfile.lumenMirrorTier = LookDevShaderLabPresetCatalog.NormalizeLumenTier(effectiveTier);
            EnsureSh3ProbeGrid()?.SetConfiguredTierString(_host.ActiveLookDevProfile.lumenMirrorTier);
        }

        internal void ApplyLookDevProfileJson(string profileJson)
        {
            LookDevShaderLabProfile parsed = null;
            if (!string.IsNullOrWhiteSpace(profileJson))
            {
                try { parsed = JsonUtility.FromJson<LookDevShaderLabProfile>(profileJson); }
                catch (Exception) { parsed = null; }
            }
            _host.ActiveLookDevProfile = LookDevShaderLabPresetCatalog.Sanitize(parsed);
            EnsureSh3ProbeGrid()?.SetConfiguredTierString(_host.ActiveLookDevProfile.lumenMirrorTier);
            if (_host.AvatarRoot != null)
            {
                MiyukiLookDevShaderLabApplier.ApplyProfile(_host.AvatarRoot.gameObject, _host.ActiveLookDevProfile, context: null);
            }
        }

        internal void ResetLookDevProfile()
        {
            string preservedTier = _host.ActiveLookDevProfile?.lumenMirrorTier ?? "Auto";
            _host.ActiveLookDevProfile = LookDevShaderLabPresetCatalog.CreateCalibratedDefault();
            _host.ActiveLookDevProfile.lumenMirrorTier = LookDevShaderLabPresetCatalog.NormalizeLumenTier(preservedTier);
            EnsureSh3ProbeGrid()?.SetConfiguredTierString(_host.ActiveLookDevProfile.lumenMirrorTier);
            if (_host.AvatarRoot != null)
            {
                MiyukiLookDevShaderLabApplier.ResetToCalibrated(_host.AvatarRoot.gameObject, context: null);
            }
        }

        internal void SetRealityLockStateJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                EnsureSh3ProbeGrid()?.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, Color.white, 0f);
                return;
            }
            try
            {
                var p = JsonUtility.FromJson<MobileRealityLockPayload>(json);
                if (p == null || !p.active)
                {
                    EnsureSh3ProbeGrid()?.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, Color.white, 0f);
                    return;
                }
                Color clamped = LumenMirrorLightMath.ClampExternalBounceTint(new Color(p.r, p.g, p.b, 1f));
                float w = float.IsFinite(p.weight) ? Mathf.Clamp01(p.weight) : 0.75f;
                EnsureSh3ProbeGrid()?.SetExternalBounceTintSlot(Sh3ExternalTintSlot.RealityLock, clamped, w);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MiyukiMobileBootstrap] Malformed Reality Lock JSON: {ex.Message}");
            }
        }

        internal void ApplyEnvironmentPreset(string preset)
        {
            _environmentPreset = string.IsNullOrWhiteSpace(preset) ? "Studio Dark" : preset.Trim();
            if (_environmentPreset.Equals("AR Desk Mode", StringComparison.OrdinalIgnoreCase))
            {
                _host.SetArPassthrough(true);
                UpdateAnimeRampTimeBlend();
                return;
            }
            _host.SetArPassthrough(false);
            Color bg = ResolveBackgroundColor(_environmentPreset);
            if (_host.MainCamera != null)
            {
                _host.MainCamera.clearFlags = CameraClearFlags.SolidColor;
                _host.MainCamera.backgroundColor = bg;
            }
            ApplyPresetLighting(_environmentPreset);
            UpdateAnimeRampTimeBlend();
        }

        internal void OnArPassthroughChanged(bool enabled)
        {
            if (_host.MainCamera != null)
            {
                _host.MainCamera.clearFlags = CameraClearFlags.SolidColor;
                _host.MainCamera.backgroundColor = enabled ? new Color(0f, 0f, 0f, 0f) : ResolveBackgroundColor(_environmentPreset);
            }
            if (_host.StageRoot != null)
            {
                _host.StageRoot.SetActive(!enabled);
            }
            if (!enabled)
            {
                ApplyPresetLighting(_environmentPreset);
                EnsureSh3ProbeGrid()?.SetArLightEstimate(false, 0f, Color.white);
                if (_moodWeatherActive)
                {
                    EnsureSh3ProbeGrid()?.SetExternalBounceTint(_moodWeatherTint, 0.72f);
                }
            }
            SyncMobileWeatherParticles();
        }

        internal void SetArLightEstimate(float luxNorm, float r, float g, float b)
        {
            _arLightLux = Mathf.Clamp01(luxNorm);
            _arLightTint = new Color(Mathf.Clamp(r, 0.75f, 1.25f), Mathf.Clamp(g, 0.75f, 1.25f), Mathf.Clamp(b, 0.75f, 1.25f));
            bool arPassthrough = _host.ArWalkAndDepth.ArPassthrough;
            if (arPassthrough && _host.KeyLight != null)
            {
                _host.KeyLight.intensity = Mathf.Lerp(0.75f, 1.85f, _arLightLux);
                _host.KeyLight.color = _arLightTint;
            }
            EnsureSh3ProbeGrid()?.SetArLightEstimate(arPassthrough, _arLightLux, _arLightTint);
        }

        internal void OnPerformanceTierChanged(string tier)
        {
            EnsureSh3ProbeGrid()?.SetThermalPerformanceTier(tier);
            SyncMobileWeatherParticles();
        }

        internal void UpdateAnimeRampTimeBlend()
        {
            string p = (_workPeriod ?? "Auto").Trim().ToLowerInvariant();
            Vector4 weights;
            if (p == "morning" || p == "noon" || p == "day")
            {
                weights = new Vector4(1f, 0f, 0f, 0f);
            }
            else if (p == "sunset")
            {
                weights = new Vector4(0f, 1f, 0f, 0f);
            }
            else if (p == "night")
            {
                weights = new Vector4(0f, 0f, 1f, 0f);
            }
            else
            {
                string env = (_environmentPreset ?? "Studio Dark").Trim().ToLowerInvariant();
                if (env == "daylight sun" || env == "ar desk mode")
                {
                    weights = new Vector4(1f, 0f, 0f, 0f);
                }
                else if (env == "sunset warmth")
                {
                    weights = new Vector4(0f, 1f, 0f, 0f);
                }
                else
                {
                    weights = new Vector4(0f, 0f, 1f, 0f);
                }
            }
            Shader.SetGlobalVector(RampTimeBlendId, weights);
        }

        private static Color ResolveBackgroundColor(string preset)
        {
            switch ((preset ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "daylight sun": return new Color(0.18f, 0.24f, 0.34f, 1f);
                case "sunset warmth": return new Color(0.19f, 0.12f, 0.16f, 1f);
                case "midnight neon": return new Color(0.05f, 0.06f, 0.14f, 1f);
                default: return new Color(0.04f, 0.06f, 0.11f, 1f);
            }
        }

        private void ApplyPresetLighting(string preset)
        {
            string norm = (preset ?? string.Empty).Trim().ToLowerInvariant();
            Color centerCol, midCol, outerCol;
            Light keyLight = _host.KeyLight;
            Light rimLight = _host.RimLight;
            if (keyLight != null)
            {
                switch (norm)
                {
                    case "daylight sun":
                        keyLight.color = new Color(1.0f, 0.98f, 0.94f);
                        keyLight.intensity = 1.55f;
                        if (rimLight != null) rimLight.color = new Color(0.86f, 0.94f, 1.0f);
                        break;
                    case "sunset warmth":
                        keyLight.color = new Color(1.0f, 0.78f, 0.62f);
                        keyLight.intensity = 1.45f;
                        if (rimLight != null) rimLight.color = new Color(1.0f, 0.68f, 0.80f);
                        break;
                    case "midnight neon":
                        keyLight.color = new Color(0.76f, 0.86f, 1.0f);
                        keyLight.intensity = 1.25f;
                        if (rimLight != null) rimLight.color = new Color(0.95f, 0.55f, 1.0f);
                        break;
                    default:
                        keyLight.color = new Color(1.0f, 0.96f, 0.92f);
                        keyLight.intensity = 1.35f;
                        if (rimLight != null) rimLight.color = new Color(0.95f, 0.88f, 1.0f);
                        break;
                }
            }

            switch (norm)
            {
                case "daylight sun":
                    centerCol = new Color(0.28f, 0.38f, 0.54f, 1f);
                    midCol = new Color(0.18f, 0.25f, 0.38f, 1f);
                    outerCol = new Color(0.10f, 0.14f, 0.24f, 1f);
                    break;
                case "sunset warmth":
                    centerCol = new Color(0.32f, 0.19f, 0.24f, 1f);
                    midCol = new Color(0.20f, 0.12f, 0.18f, 1f);
                    outerCol = new Color(0.09f, 0.06f, 0.12f, 1f);
                    break;
                case "midnight neon":
                    centerCol = new Color(0.12f, 0.14f, 0.30f, 1f);
                    midCol = new Color(0.06f, 0.07f, 0.18f, 1f);
                    outerCol = new Color(0.02f, 0.03f, 0.09f, 1f);
                    break;
                default:
                    centerCol = new Color(0.10f, 0.14f, 0.24f, 1f);
                    midCol = new Color(0.05f, 0.08f, 0.15f, 1f);
                    outerCol = new Color(0.02f, 0.03f, 0.07f, 1f);
                    break;
            }
            if (_backdropMat != null)
            {
                if (_backdropMat.HasProperty("_CenterColor")) _backdropMat.SetColor("_CenterColor", centerCol);
                if (_backdropMat.HasProperty("_MidColor")) _backdropMat.SetColor("_MidColor", midCol);
                if (_backdropMat.HasProperty("_OuterColor")) _backdropMat.SetColor("_OuterColor", outerCol);
                if (_backdropMat.HasProperty("_BaseColor")) _backdropMat.SetColor("_BaseColor", midCol);
            }
        }

        internal void Dispose()
        {
            if (_backdropMat != null)
            {
                UnityEngine.Object.Destroy(_backdropMat);
                _backdropMat = null;
            }
            if (_mobileWeatherParticles != null)
            {
                UnityEngine.Object.Destroy(_mobileWeatherParticles.gameObject);
                _mobileWeatherParticles = null;
            }
            if (_mobileWeatherParticleMat != null)
            {
                UnityEngine.Object.Destroy(_mobileWeatherParticleMat);
                _mobileWeatherParticleMat = null;
            }
        }
    }
}
