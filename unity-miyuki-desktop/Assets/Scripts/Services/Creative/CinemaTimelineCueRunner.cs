using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using JoyfulPascal.Desktop.Avatar;
using JoyfulPascal.Miyuki.Core;
using UnityEngine;

namespace JoyfulPascal.Desktop.Creative
{
    /// <summary>
    /// Handles U16 Non-Linear MV Timeline 2.0 sidecar persistence (<c>mv_cinema_timelines.json</c>),
    /// Preset-to-Timeline conversion, and lossless mid-song <see cref="CinemaCueEvent"/> stage
    /// execution with guaranteed stage snapshot &amp; restoration.
    /// </summary>
    internal sealed class CinemaTimelineCueRunner
    {
        [Serializable]
        private sealed class CinemaTimelineSidecarStore
        {
            public int schemaVersion = 1;
            public string activeTimelineId = "idol_showcase_timeline";
            public List<CinemaTimelineDocument> timelines = new List<CinemaTimelineDocument>();
        }

        private readonly MiyukiUnityBridge _bridge;
        private readonly string _storagePath;
        private readonly Dictionary<CinemaCueKind, CinemaCueEvent> _activeCueScratch = new Dictionary<CinemaCueKind, CinemaCueEvent>(8);
        private readonly Dictionary<CinemaCueKind, string> _appliedCueIds = new Dictionary<CinemaCueKind, string>(8);

        private bool _hasStageSnapshot;
        private string _savedOutfitKey;
        private string _savedBackdrop;
        private string _savedWeather;
        private string _savedEmotion;
        private bool _appliedLightingCue;

        public CinemaTimelineCueRunner(MiyukiUnityBridge bridge, string storageRoot = null)
        {
            _bridge = bridge;
            string root = !string.IsNullOrWhiteSpace(storageRoot)
                ? storageRoot
                : Path.Combine(Application.persistentDataPath, "MiyukiDesktop");
            _storagePath = Path.Combine(root, "mv_cinema_timelines.json");
        }

        public string StoragePath => _storagePath;

        public CinemaTimelineDocument LoadOrDefault(float fallbackBpm = 124f)
        {
            try
            {
                if (File.Exists(_storagePath))
                {
                    string json = File.ReadAllText(_storagePath, Encoding.UTF8);
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        var store = JsonUtility.FromJson<CinemaTimelineSidecarStore>(json);
                        if (store?.timelines != null && store.timelines.Count > 0)
                        {
                            CinemaTimelineDocument chosen = store.timelines[0];
                            if (!string.IsNullOrWhiteSpace(store.activeTimelineId))
                            {
                                for (int i = 0; i < store.timelines.Count; i++)
                                {
                                    if (store.timelines[i] != null &&
                                        string.Equals(store.timelines[i].timelineId, store.activeTimelineId, StringComparison.OrdinalIgnoreCase))
                                    {
                                        chosen = store.timelines[i];
                                        break;
                                    }
                                }
                            }
                            return MiyukiCinemaTimelineEvaluator.SanitizeDocument(chosen);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Debug.LogWarning($"[CinemaTimelineCueRunner] Falling back to default timeline: {ex.Message}");
            }

            return MiyukiCinemaTimelineEvaluator.CreateDefaultTimeline(fallbackBpm, 32f);
        }

        public bool SaveTimeline(CinemaTimelineDocument doc)
        {
            if (doc == null) return false;
            CinemaTimelineDocument sanitized = MiyukiCinemaTimelineEvaluator.SanitizeDocument(doc);
            sanitized.updatedAtUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var store = new CinemaTimelineSidecarStore
            {
                schemaVersion = 1,
                activeTimelineId = sanitized.timelineId,
                timelines = new List<CinemaTimelineDocument> { sanitized }
            };

            string tmp = _storagePath + ".tmp";
            try
            {
                string dir = Path.GetDirectoryName(_storagePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(tmp, JsonUtility.ToJson(store, prettyPrint: true), Encoding.UTF8);
                if (File.Exists(_storagePath))
                {
                    File.Replace(tmp, _storagePath, null);
                }
                else
                {
                    File.Move(tmp, _storagePath);
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                Debug.LogWarning($"[CinemaTimelineCueRunner] Failed to save sidecar timeline: {ex.Message}");
                return false;
            }
        }

        public static CinemaTimelineDocument ConvertPresetToTimeline(
            MvDirectorPreset preset,
            float bpm,
            float durationBeats,
            Vector3 focusCenter,
            float distMeters,
            Vector3? soloistPelvis,
            float eyeOffsetMeters)
        {
            MvDirectorPreset p = preset ?? new MvDirectorPreset();
            float safeBpm = Mathf.Clamp(bpm > 1f ? bpm : 124f, 60f, 180f);
            float safeDur = Mathf.Clamp(durationBeats >= 8f ? durationBeats : 32f, 8f, 128f);
            int interval = Math.Max(2, p.BeatCutInterval > 0 ? p.BeatCutInterval : 4);
            var doc = new CinemaTimelineDocument
            {
                schemaVersion = 1,
                timelineId = $"tl_{p.PresetId.ToLowerInvariant()}",
                title = $"{p.DisplayName} Timeline",
                bpm = safeBpm,
                durationBeats = safeDur,
                beatSnapDivision = 4
            };

            if (p.ContinuousGlide)
            {
                int steps = Mathf.Max(4, Mathf.RoundToInt(safeDur / 4f));
                for (int i = 0; i <= steps; i++)
                {
                    float beat = Mathf.Min(safeDur, i * (safeDur / steps));
                    MusicVideoDirectorService.ComputeOneTakeContinuousPose(
                        beat, focusCenter, distMeters, p.RollAngleDeg, p.DofBokehEnabled,
                        out Vector3 pos, out Vector3 tgt, out float fov, out float roll,
                        out _, out _, out _, eyeOffsetMeters, 0f);
                    doc.keyframes.Add(new CinemaCameraKeyframe
                    {
                        keyframeId = $"kf_glide_{i}",
                        beat = beat,
                        position = pos,
                        target = tgt,
                        fov = fov,
                        rollDeg = roll,
                        bokehEnabled = p.DofBokehEnabled,
                        autoFocusEye = true,
                        focusDistance = Vector3.Distance(pos, tgt),
                        aperture = 3.2f,
                        focalLength = 50f,
                        hardCut = false
                    });
                }
            }
            else
            {
                int shotSteps = Math.Max(1, Mathf.CeilToInt(safeDur / interval));
                for (int s = 0; s < shotSteps; s++)
                {
                    float startBeat = s * interval;
                    float endBeat = Mathf.Min(safeDur, (s + 1) * interval);
                    MusicVideoDirectorService.ComputeShotForBeat(
                        Mathf.FloorToInt(startBeat), startBeat, p, interval,
                        out MvShotStyle shot, out _, out _);

                    MusicVideoDirectorService.ComputeShotCameraPose(
                        shot, 0.0f, focusCenter, distMeters, soloistPelvis, p.RollAngleDeg, p.DofBokehEnabled,
                        out Vector3 pos0, out Vector3 tgt0, out float fov0, out float roll0,
                        out _, out _, out _, eyeOffsetMeters, 0f);
                    MusicVideoDirectorService.ComputeShotCameraPose(
                        shot, 1.0f, focusCenter, distMeters, soloistPelvis, p.RollAngleDeg, p.DofBokehEnabled,
                        out Vector3 pos1, out Vector3 tgt1, out float fov1, out float roll1,
                        out _, out _, out _, eyeOffsetMeters, 0f);

                    bool bokeh = p.DofBokehEnabled && (shot == MvShotStyle.SoloistCloseUp || shot == MvShotStyle.LowHeroPushIn || shot == MvShotStyle.CraneOrbit);
                    float aperture = shot == MvShotStyle.SoloistCloseUp ? 2.0f : 2.8f;
                    float focal = shot == MvShotStyle.SoloistCloseUp ? 75f : 55f;

                    doc.keyframes.Add(new CinemaCameraKeyframe
                    {
                        keyframeId = $"kf_s{s}_in",
                        beat = startBeat,
                        position = pos0,
                        target = tgt0,
                        fov = fov0,
                        rollDeg = roll0,
                        bokehEnabled = bokeh,
                        autoFocusEye = true,
                        focusDistance = Vector3.Distance(pos0, tgt0),
                        aperture = aperture,
                        focalLength = focal,
                        hardCut = s > 0
                    });
                    doc.keyframes.Add(new CinemaCameraKeyframe
                    {
                        keyframeId = $"kf_s{s}_out",
                        beat = endBeat,
                        position = pos1,
                        target = tgt1,
                        fov = fov1,
                        rollDeg = roll1,
                        bokehEnabled = bokeh,
                        autoFocusEye = true,
                        focusDistance = Vector3.Distance(pos1, tgt1),
                        aperture = aperture,
                        focalLength = focal,
                        hardCut = false
                    });
                }
            }

            if (p.SparkleWeatherBurst)
            {
                doc.cues.Add(new CinemaCueEvent
                {
                    cueId = "cue_sparkle_chorus",
                    beat = Mathf.Min(safeDur * 0.5f, 8f),
                    durationBeats = 2f,
                    kind = CinemaCueKind.SparkleBurst,
                    payload = "burst",
                    floatValue = 0.9f
                });
            }

            return MiyukiCinemaTimelineEvaluator.SanitizeDocument(doc);
        }

        public void SnapshotStageState()
        {
            if (_hasStageSnapshot || _bridge == null) return;
            _savedOutfitKey = _bridge.WardrobeController != null ? _bridge.WardrobeController.CurrentOutfitKey : string.Empty;
            _savedBackdrop = _bridge.CurrentBackdropPreset ?? string.Empty;
            _savedWeather = _bridge.CurrentWeatherPreset ?? string.Empty;
            _savedEmotion = _bridge.CurrentEmotion ?? "neutral";
            _appliedLightingCue = false;
            _appliedCueIds.Clear();
            _hasStageSnapshot = true;
        }

        public void ApplyCuesAtBeat(CinemaTimelineDocument doc, float beat, bool immediate, Action triggerSparkleBurst)
        {
            if (_bridge == null || doc?.cues == null || doc.cues.Count == 0) return;
            // Respect Option 1 Visible-Hands ASMR: never fire disruptive mid-song stage cues during AsmrHeadRest
            if (_bridge.IsAsmrHeadRestActive) return;

            if (!_hasStageSnapshot) SnapshotStageState();

            MiyukiCinemaTimelineEvaluator.EvaluateActiveCues(doc.cues, beat, _activeCueScratch);

            foreach (var kvp in _activeCueScratch)
            {
                CinemaCueKind kind = kvp.Key;
                CinemaCueEvent cue = kvp.Value;
                if (_appliedCueIds.TryGetValue(kind, out string prevId) &&
                    string.Equals(prevId, cue.cueId, StringComparison.Ordinal))
                {
                    continue;
                }
                _appliedCueIds[kind] = cue.cueId;
                ExecuteCue(cue, immediate, triggerSparkleBurst);
            }

            // Revert any previously applied cue kind that is no longer active at this beat (backward scrub or cue expiry)
            if (_appliedCueIds.Count > 0)
            {
                var expiredKinds = new List<CinemaCueKind>(4);
                foreach (var kvp in _appliedCueIds)
                {
                    if (!_activeCueScratch.ContainsKey(kvp.Key))
                    {
                        expiredKinds.Add(kvp.Key);
                    }
                }
                for (int i = 0; i < expiredKinds.Count; i++)
                {
                    CinemaCueKind expired = expiredKinds[i];
                    _appliedCueIds.Remove(expired);
                    RevertSingleCueKind(expired);
                }
            }
        }

        private void RevertSingleCueKind(CinemaCueKind kind)
        {
            if (_bridge == null || !_hasStageSnapshot) return;
            switch (kind)
            {
                case CinemaCueKind.Wardrobe:
                    if (_bridge.WardrobeController != null && !string.IsNullOrEmpty(_savedOutfitKey))
                    {
                        _bridge.WardrobeController.SetOutfit(_savedOutfitKey, playShimmerFx: false);
                    }
                    break;
                case CinemaCueKind.Stage:
                    if (!string.IsNullOrEmpty(_savedBackdrop)) _bridge.SetBackdropPreset(_savedBackdrop);
                    break;
                case CinemaCueKind.Weather:
                    if (!string.IsNullOrEmpty(_savedWeather)) _bridge.SetWeatherPreset(_savedWeather, immediate: true);
                    break;
                case CinemaCueKind.Expression:
                    if (!string.IsNullOrEmpty(_savedEmotion)) _bridge.SetExpression(_savedEmotion);
                    break;
                case CinemaCueKind.Lighting:
                    if (_appliedLightingCue)
                    {
                        _bridge.ClearPhotoLightingOverride();
                        _appliedLightingCue = false;
                    }
                    break;
                case CinemaCueKind.Bokeh:
                    _bridge.CameraDirector?.ClearBokehDofOverride(onlyIfOwnedByExternal: true);
                    break;
            }
        }

        public void RestoreStageState()
        {
            if (!_hasStageSnapshot) return;
            _hasStageSnapshot = false;

            if (_bridge != null)
            {
                if (_appliedLightingCue)
                {
                    _bridge.ClearPhotoLightingOverride();
                    _appliedLightingCue = false;
                }
                if (_appliedCueIds.ContainsKey(CinemaCueKind.Wardrobe) && _bridge.WardrobeController != null && !string.IsNullOrEmpty(_savedOutfitKey))
                {
                    _bridge.WardrobeController.SetOutfit(_savedOutfitKey, playShimmerFx: false);
                }
                if (_appliedCueIds.ContainsKey(CinemaCueKind.Stage) && !string.IsNullOrEmpty(_savedBackdrop))
                {
                    _bridge.SetBackdropPreset(_savedBackdrop);
                }
                if (_appliedCueIds.ContainsKey(CinemaCueKind.Weather) && !string.IsNullOrEmpty(_savedWeather))
                {
                    _bridge.SetWeatherPreset(_savedWeather, immediate: true);
                }
                if (_appliedCueIds.ContainsKey(CinemaCueKind.Expression) && !string.IsNullOrEmpty(_savedEmotion))
                {
                    _bridge.SetExpression(_savedEmotion);
                }
            }
            _appliedCueIds.Clear();
        }

        private void ExecuteCue(CinemaCueEvent cue, bool immediate, Action triggerSparkleBurst)
        {
            if (_bridge == null || cue == null) return;
            string payload = cue.payload ?? string.Empty;

            switch (cue.kind)
            {
                case CinemaCueKind.Wardrobe:
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        _bridge.WardrobeController?.SetOutfit(payload, playShimmerFx: !immediate);
                    }
                    break;

                case CinemaCueKind.Stage:
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        _bridge.SetBackdropPreset(payload);
                    }
                    break;

                case CinemaCueKind.Weather:
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        _bridge.SetWeatherPreset(payload, immediate: immediate);
                    }
                    break;

                case CinemaCueKind.Expression:
                    if (!string.IsNullOrWhiteSpace(payload))
                    {
                        _bridge.SetExpression(payload);
                    }
                    break;

                case CinemaCueKind.Lighting:
                    ApplyLightingCue(payload, cue.floatValue);
                    break;

                case CinemaCueKind.Bokeh:
                    ApplyBokehCue(payload, cue.floatValue, immediate);
                    break;

                case CinemaCueKind.SparkleBurst:
                    triggerSparkleBurst?.Invoke();
                    break;
            }
        }

        private void ApplyLightingCue(string presetName, float scale)
        {
            float gain = Mathf.Clamp(scale > 0.05f ? scale : 1f, 0.25f, 2.5f);
            string key = (presetName ?? string.Empty).Trim().ToLowerInvariant();
            if (key.Contains("golden"))
            {
                _bridge.SetPhotoLightingOverride(1.35f * gain, -34f, 28f, 1.15f * gain, new Color(1.0f, 0.78f, 0.45f, 1f), 0.70f);
            }
            else if (key.Contains("neon"))
            {
                _bridge.SetPhotoLightingOverride(0.95f * gain, 42f, 32f, 1.65f * gain, new Color(0.35f, 0.85f, 1.0f, 1f), 0.48f);
            }
            else if (key.Contains("moon"))
            {
                _bridge.SetPhotoLightingOverride(0.88f * gain, -18f, 44f, 0.92f * gain, new Color(0.66f, 0.76f, 1.0f, 1f), 0.54f);
            }
            else
            {
                _bridge.SetPhotoLightingOverride(1.05f * gain, 22f, 36f, 0.65f * gain, new Color(0.78f, 0.90f, 1.0f, 1f), 0.62f);
            }
            _appliedLightingCue = true;
        }

        private void ApplyBokehCue(string payload, float apertureValue, bool immediate)
        {
            var camDir = _bridge.CameraDirector;
            if (camDir == null) return;
            bool enable = !string.Equals(payload, "off", StringComparison.OrdinalIgnoreCase);
            if (!enable)
            {
                camDir.ClearBokehDofOverride(onlyIfOwnedByExternal: true);
                return;
            }
            float aperture = apertureValue >= 1.8f && apertureValue <= 8.0f ? apertureValue : 2.2f;
            camDir.SetBokehDofOverride(
                autoFocusEye: true,
                manualFocusDistanceMeters: 2.0f,
                apertureFStop: aperture,
                focalLengthMm: 62f,
                immediate: immediate,
                ownedByExternalOverride: true);
        }
    }
}
