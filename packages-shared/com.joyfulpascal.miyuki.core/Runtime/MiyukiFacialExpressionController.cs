using System;
using System.Collections.Generic;
using UniVRM10;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Owns VRM 1.0 facial expression blending, micro-expressions, blink suppression and
    /// saccade/double-blink state machine, viseme coarticulation &amp; coupled jaw/cheek motion,
    /// body proportions, ASMR eye gaze, seated drape weights, and dance facial/LookAt arbitration.
    /// </summary>
    public sealed class MiyukiFacialExpressionController
    {
        public static readonly HashSet<string> ValidEmotions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "neutral", "happy", "angry", "sad", "relaxed", "surprised"
        };

        public static readonly HashSet<string> ValidVisemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "aa", "ih", "ou", "ee", "oh"
        };

        public static readonly HashSet<string> ValidMicroExpressions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cheekBlush", "softCatSmile", "sleepyHalfLid", "curiousPout", "yawnOpen"
        };

        private static readonly Dictionary<string, (ExpressionPreset preset, string[] shapeNames)> EmotionBlendShapeMap =
            new Dictionary<string, (ExpressionPreset, string[])>(StringComparer.OrdinalIgnoreCase)
            {
                { "neutral", (ExpressionPreset.neutral, Array.Empty<string>()) },
                { "happy", (ExpressionPreset.happy, new[] { "Face.M_F00_000_00_Fcl_ALL_Joy", "happy" }) },
                { "angry", (ExpressionPreset.angry, new[] { "Face.M_F00_000_00_Fcl_ALL_Angry", "angry" }) },
                { "sad", (ExpressionPreset.sad, new[] { "Face.M_F00_000_00_Fcl_ALL_Sorrow", "sad" }) },
                { "relaxed", (ExpressionPreset.relaxed, new[] { "Face.M_F00_000_00_Fcl_ALL_Fun", "relaxed" }) },
                { "surprised", (ExpressionPreset.surprised, new[] { "Face.M_F00_000_00_Fcl_ALL_Surprised", "surprised" }) }
            };

        private static readonly Dictionary<string, (ExpressionPreset preset, string[] shapeNames)> VisemeBlendShapeMap =
            new Dictionary<string, (ExpressionPreset, string[])>(StringComparer.OrdinalIgnoreCase)
            {
                { "aa", (ExpressionPreset.aa, new[] { "Face.M_F00_000_00_Fcl_MTH_A", "aa" }) },
                { "ih", (ExpressionPreset.ih, new[] { "Face.M_F00_000_00_Fcl_MTH_I", "ih" }) },
                { "ou", (ExpressionPreset.ou, new[] { "Face.M_F00_000_00_Fcl_MTH_U", "ou" }) },
                { "ee", (ExpressionPreset.ee, new[] { "Face.M_F00_000_00_Fcl_MTH_E", "ee" }) },
                { "oh", (ExpressionPreset.oh, new[] { "Face.M_F00_000_00_Fcl_MTH_O", "oh" }) }
            };

        private static readonly ExpressionKey PresetBlinkKey = ExpressionKey.CreateFromPreset(ExpressionPreset.blink);
        private static readonly ExpressionKey PresetBlinkLeftKey = ExpressionKey.CreateFromPreset(ExpressionPreset.blinkLeft);
        private static readonly ExpressionKey PresetBlinkRightKey = ExpressionKey.CreateFromPreset(ExpressionPreset.blinkRight);
        private static readonly ExpressionKey PresetLookUpKey = ExpressionKey.CreateFromPreset(ExpressionPreset.lookUp);
        private static readonly ExpressionKey PresetLookDownKey = ExpressionKey.CreateFromPreset(ExpressionPreset.lookDown);
        private static readonly ExpressionKey PresetLookLeftKey = ExpressionKey.CreateFromPreset(ExpressionPreset.lookLeft);
        private static readonly ExpressionKey PresetLookRightKey = ExpressionKey.CreateFromPreset(ExpressionPreset.lookRight);

        private static readonly string[] BlinkFallbackShapeNames = { "Face.M_F00_000_00_Fcl_EYE_Close", "blink" };
        private static readonly string[] BlinkLeftFallbackShapeNames = { "Face.M_F00_000_00_Fcl_EYE_Close_L" };
        private static readonly string[] BlinkRightFallbackShapeNames = { "Face.M_F00_000_00_Fcl_EYE_Close_R" };
        private static readonly string[] LookUpFallbackShapeNames = { "lookUp" };
        private static readonly string[] LookDownFallbackShapeNames = { "lookDown" };
        private static readonly string[] LookLeftFallbackShapeNames = { "lookLeft" };
        private static readonly string[] LookRightFallbackShapeNames = { "lookRight" };

        private static readonly Dictionary<ExpressionPreset, ExpressionKey> PresetExpressionKeyCache =
            new Dictionary<ExpressionPreset, ExpressionKey>
            {
                { ExpressionPreset.happy, ExpressionKey.CreateFromPreset(ExpressionPreset.happy) },
                { ExpressionPreset.angry, ExpressionKey.CreateFromPreset(ExpressionPreset.angry) },
                { ExpressionPreset.sad, ExpressionKey.CreateFromPreset(ExpressionPreset.sad) },
                { ExpressionPreset.relaxed, ExpressionKey.CreateFromPreset(ExpressionPreset.relaxed) },
                { ExpressionPreset.surprised, ExpressionKey.CreateFromPreset(ExpressionPreset.surprised) },
                { ExpressionPreset.neutral, ExpressionKey.CreateFromPreset(ExpressionPreset.neutral) },
                { ExpressionPreset.aa, ExpressionKey.CreateFromPreset(ExpressionPreset.aa) },
                { ExpressionPreset.ih, ExpressionKey.CreateFromPreset(ExpressionPreset.ih) },
                { ExpressionPreset.ou, ExpressionKey.CreateFromPreset(ExpressionPreset.ou) },
                { ExpressionPreset.ee, ExpressionKey.CreateFromPreset(ExpressionPreset.ee) },
                { ExpressionPreset.oh, ExpressionKey.CreateFromPreset(ExpressionPreset.oh) },
                { ExpressionPreset.blink, PresetBlinkKey },
                { ExpressionPreset.blinkLeft, PresetBlinkLeftKey },
                { ExpressionPreset.blinkRight, PresetBlinkRightKey },
                { ExpressionPreset.lookUp, PresetLookUpKey },
                { ExpressionPreset.lookDown, PresetLookDownKey },
                { ExpressionPreset.lookLeft, PresetLookLeftKey },
                { ExpressionPreset.lookRight, PresetLookRightKey },
            };

        private static readonly HashSet<string> KnownDanceFacialKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "happy", "angry", "sad", "relaxed", "surprised", "neutral",
            "blink", "blinkLeft", "blinkRight",
            "aa", "ih", "ou", "ee", "oh",
            "lookUp", "lookDown", "lookLeft", "lookRight",
            "cheekBlush", "softCatSmile", "sleepyHalfLid", "curiousPout", "yawnOpen",
            "Sit_Chair_Drape", "Lean_Desk_Drape"
        };

        private struct CachedMorphBinding
        {
            public SkinnedMeshRenderer smr;
            public int index;
            public float weight;
        }

        private readonly VisemeCoarticulationDamper _visemeDamper = new VisemeCoarticulationDamper(ValidVisemes);
        private readonly SpeechArticulationDamper _speechDamper = new SpeechArticulationDamper();
        private readonly FacialBlendArbiter _facialArbiter = new FacialBlendArbiter();
        private readonly Dictionary<string, float> _visemeWeightsOut = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _currentEmotionWeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _currentVisemeWeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _microExpressionWeights = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _effectiveMicroExpressionWeights = new Dictionary<string, float>(8, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _arkitMicroInputScratch = new Dictionary<string, float>(8, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _arkitMicroWeightsBuffer = new Dictionary<string, float>(16, StringComparer.Ordinal);
        private readonly Dictionary<string, float> _arkitSpeechWeightsBuffer = new Dictionary<string, float>(32, StringComparer.Ordinal);
        private readonly Dictionary<string, float> _liveArkit52WeightsBuffer = new Dictionary<string, float>(64, StringComparer.Ordinal);
        private readonly Dictionary<string, float> _liveArkitVrmSynthScratch = new Dictionary<string, float>(24, StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _hybridArkitMicroTouchedShapes = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _hybridArkitSpeechTouchedShapes = new HashSet<string>(StringComparer.Ordinal);
        private bool _hasActiveLiveArkit52;
        private readonly Dictionary<string, bool> _nativeCustomExprPresenceCache = new Dictionary<string, bool>(8, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _arkitWeightsBuffer = new Dictionary<string, float>(64, StringComparer.Ordinal);

        private readonly Dictionary<SkinnedMeshRenderer, Dictionary<string, int>> _meshBlendShapeIndexCache =
            new Dictionary<SkinnedMeshRenderer, Dictionary<string, int>>(12);
        private readonly Dictionary<SkinnedMeshRenderer, Dictionary<string, int>> _meshArkitIndexCache =
            new Dictionary<SkinnedMeshRenderer, Dictionary<string, int>>(12);
        private readonly HashSet<ExpressionKey> _vrmRuntimeExpressionKeys = new HashSet<ExpressionKey>();
        private Vrm10Instance _cachedVrmKeysOwner;
        private bool _vrmCacheBuilt;
        private bool _arkitDetectionEvaluated;
        private bool _hasArkit52Fallback;
        private int _detectedArkit52Count;
        private SkinnedMeshRenderer _lastArkitPrimaryMesh;
        private int _lastArkitMeshArrayLen = -1;
        private Vrm10Instance _lastArkitVrmInstance;
        private bool _lastArkitVrmRuntimeReady;
        private readonly Dictionary<string, ExpressionKey> _customExpressionKeyCache =
            new Dictionary<string, ExpressionKey>(16, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, CachedMorphBinding[]> _customMorphBindingCache =
            new Dictionary<string, CachedMorphBinding[]>(16, StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _activeExtraDanceCustomExprs = new List<string>(8);

        private bool _useCoarticulatedVisemes;
        private bool _useSpeechArticulation;
        private SpeechArticulationFrame _activeSpeechFrame;
        private ResolvedAvatarRenderProfile _renderProfile = ResolvedAvatarRenderProfile.AnimeToon;
        private bool _appliedSpeechSurprisedBoostLastFrame;
        private bool _appliedSpeechMicroAccentLastFrame;
        private bool _appliedSpeechOrCoupledMicroLastFrame;
        private bool _pendingSpeechCleanupOnLegacySwitch;
        private float _livePoseDirectSpeechBlend = -1f;
        private float _speechPoutAccent;
        private float _speechBreathYawnAccent;
        private float _speechSurprisedAccent;
        private float _expressionBlendSeconds = 0.16f;
        private float _currentBlinkWeight;
        private float _currentBlinkLeftExtra;
        private float _currentBlinkRightExtra;
        private float _coupledJawOpenWeight;
        private float _coupledCheekSmileWeight;
        private float _sitChairDrapeWeight;
        private float _leanDeskDrapeWeight;
        private float _asmrLookUpWeight;
        private float _currentLookDownWeight;
        private float _currentLookLeftWeight;
        private float _currentLookRightWeight;
        private float _asmrConvergenceDeg;

        private float _currentBust;
        private float _currentWaist;
        private float _currentHip;
        private float _currentThigh;

        private float _moodSleepyHalfLidBias;
        private float _moodSoftCatSmileBias;
        private float _moodCheekBlushBias;
        private float _blinkCadenceMultiplier = 1.0f;
        private bool _appliedMoodMicroLastFrame;

        private bool _hasSavedLookAtTargetType;
        private VRM10ObjectLookAt.LookAtTargetTypes _savedLookAtTargetType;
        private bool _appliedTactileMicroLastFrame;
        private bool _appliedTactileEmotionBoostLastFrame;

        // Autonomous double-blink state machine (used when driven directly or by autonomous hosts)
        private readonly System.Random _blinkRng = new System.Random(4242);
        private float _doubleBlinkCountdown = 3.2f;
        private bool _isDoubleBlinking;
        private bool _isSecondBlinkPending;
        private bool _inSecondBlink;
        private float _doubleBlinkGapRemaining;
        private float _doubleBlinkElapsed;
        private bool _appliedRhythmWinkLastFrame;
        private MiyukiAvatarContext _context;

        public MiyukiAvatarContext AvatarContext => _context;
        public void BindContext(MiyukiAvatarContext context) => _context = context;

        public float CurrentBlinkWeight => _currentBlinkWeight;
        public float CurrentBlinkLeftExtra => _currentBlinkLeftExtra;
        public float CurrentCoupledJawOpenWeight => _coupledJawOpenWeight;
        public float CurrentCoupledCheekSmileWeight => _coupledCheekSmileWeight;
        public float SitChairDrapeWeight => _sitChairDrapeWeight;
        public float LeanDeskDrapeWeight => _leanDeskDrapeWeight;
        public float AsmrLookUpWeight => _asmrLookUpWeight;
        public float AsmrConvergenceDeg => _asmrConvergenceDeg;
        public float CurrentBust => _currentBust;
        public float CurrentWaist => _currentWaist;
        public float CurrentHip => _currentHip;
        public float CurrentThigh => _currentThigh;
        public float MoodSleepyHalfLidBias => _moodSleepyHalfLidBias;
        public float MoodSoftCatSmileBias => _moodSoftCatSmileBias;
        public float MoodCheekBlushBias => _moodCheekBlushBias;
        public float BlinkCadenceMultiplier => _blinkCadenceMultiplier;

        public void SetMoodMicroExpressionBias(
            float sleepyHalfLidBias,
            float softCatSmileBias,
            float cheekBlushBias,
            float blinkCadenceMultiplier = 1.0f)
        {
            _moodSleepyHalfLidBias = (!float.IsNaN(sleepyHalfLidBias) && !float.IsInfinity(sleepyHalfLidBias))
                ? Mathf.Clamp01(sleepyHalfLidBias)
                : 0f;
            _moodSoftCatSmileBias = (!float.IsNaN(softCatSmileBias) && !float.IsInfinity(softCatSmileBias))
                ? Mathf.Clamp01(softCatSmileBias)
                : 0f;
            _moodCheekBlushBias = (!float.IsNaN(cheekBlushBias) && !float.IsInfinity(cheekBlushBias))
                ? Mathf.Clamp01(cheekBlushBias)
                : 0f;
            _blinkCadenceMultiplier = (!float.IsNaN(blinkCadenceMultiplier) && !float.IsInfinity(blinkCadenceMultiplier))
                ? Mathf.Clamp(blinkCadenceMultiplier, CircadianRoutineSchedule.MinBlinkCadenceMultiplier, CircadianRoutineSchedule.MaxBlinkCadenceMultiplier)
                : 1.0f;
        }
        public float HappyWeight => _currentEmotionWeights.TryGetValue("happy", out float v) ? v : 0f;

        /// <summary>
        /// Zero-allocation evaluator computing dynamic 4-channel ARKit-52 micro-detail shader weights
        /// (browFurrow, smileDimple, cheekBlush, tearMeniscus) from active ARKit-52, emotion, and micro-expression state.
        /// </summary>
        public FaceMicroDetailWeights EvaluateCurrentMicroDetailWeights()
        {
            float browDown = 0.5f * (ReadMaxArkitWeight("browDownLeft") + ReadMaxArkitWeight("browDownRight"));
            float noseSneer = 0.5f * (ReadMaxArkitWeight("noseSneerLeft") + ReadMaxArkitWeight("noseSneerRight"));
            float smileAvg = 0.5f * (ReadMaxArkitWeight("mouthSmileLeft") + ReadMaxArkitWeight("mouthSmileRight"));
            float cheekSquint = 0.5f * (ReadMaxArkitWeight("cheekSquintLeft") + ReadMaxArkitWeight("cheekSquintRight"));
            float eyeSquint = 0.5f * (ReadMaxArkitWeight("eyeSquintLeft") + ReadMaxArkitWeight("eyeSquintRight"));
            float eyeWide = 0.5f * (ReadMaxArkitWeight("eyeWideLeft") + ReadMaxArkitWeight("eyeWideRight"));
            float browInnerUp = ReadMaxArkitWeight("browInnerUp");
            float cheekPuff = ReadMaxArkitWeight("cheekPuff");

            float happy = ReadEmotionWeight("happy");
            float angry = ReadEmotionWeight("angry");
            float sad = ReadEmotionWeight("sad");
            float surprised = ReadEmotionWeight("surprised");

            float cheekBlush = Mathf.Max(ReadEffectiveMicroWeight("cheekBlush"), _moodCheekBlushBias);
            float softCatSmile = Mathf.Max(ReadEffectiveMicroWeight("softCatSmile"), _moodSoftCatSmileBias);

            return FaceMicroDetailEvaluator.EvaluateRaw(
                browDown,
                noseSneer,
                smileAvg,
                cheekSquint,
                eyeSquint,
                eyeWide,
                browInnerUp,
                cheekPuff,
                happy,
                angry,
                sad,
                surprised,
                cheekBlush,
                softCatSmile);
        }

        private float ReadEmotionWeight(string key) =>
            _currentEmotionWeights.TryGetValue(key, out float v) ? Mathf.Clamp01(v) : 0f;

        private float ReadEffectiveMicroWeight(string key)
        {
            float eff = _effectiveMicroExpressionWeights.TryGetValue(key, out float a) ? a : 0f;
            float direct = _microExpressionWeights.TryGetValue(key, out float b) ? b : 0f;
            return Mathf.Clamp01(Mathf.Max(eff, direct));
        }

        private float ReadMaxArkitWeight(string key)
        {
            float best = 0f;
            if (_hasActiveLiveArkit52 && _liveArkit52WeightsBuffer.TryGetValue(key, out float vLive) && vLive > best) best = vLive;
            if (_arkitWeightsBuffer.TryGetValue(key, out float vFall) && vFall > best) best = vFall;
            if (_arkitMicroWeightsBuffer.TryGetValue(key, out float vMic) && vMic > best) best = vMic;
            if (_arkitSpeechWeightsBuffer.TryGetValue(key, out float vSp) && vSp > best) best = vSp;
            return Mathf.Clamp01(best);
        }
        public bool IsVrmCacheBuilt => _vrmCacheBuilt;
        public bool HasArkit52Fallback => _hasArkit52Fallback;
        public int DetectedArkit52Count => _detectedArkit52Count;
        public ResolvedAvatarRenderProfile RenderProfile => _renderProfile;
        public SpeechArticulationFrame CurrentSpeechArticulationFrame => _activeSpeechFrame;
        public float WebcamSpeechDominance => _facialArbiter.SpeechDominance01;

        public void SetRenderProfile(ResolvedAvatarRenderProfile profile)
        {
            _renderProfile = profile;
        }

        public void InitializeEmotionWeights(string currentEmotion)
        {
            foreach (string em in ValidEmotions)
            {
                _currentEmotionWeights[em] = string.Equals(em, currentEmotion, StringComparison.OrdinalIgnoreCase) ? 1f : 0f;
            }
        }

        public void InvalidateCaches()
        {
            _cachedVrmKeysOwner = null;
            _vrmCacheBuilt = false;
            _arkitDetectionEvaluated = false;
            _hasArkit52Fallback = false;
            _detectedArkit52Count = 0;
            _lastArkitPrimaryMesh = null;
            _lastArkitMeshArrayLen = -1;
            _lastArkitVrmInstance = null;
            _lastArkitVrmRuntimeReady = false;
            _vrmRuntimeExpressionKeys.Clear();
            _customMorphBindingCache.Clear();
            _meshBlendShapeIndexCache.Clear();
            _meshArkitIndexCache.Clear();
            _nativeCustomExprPresenceCache.Clear();
            _hybridArkitMicroTouchedShapes.Clear();
            _hybridArkitSpeechTouchedShapes.Clear();
            _hasActiveLiveArkit52 = false;
            _liveArkit52WeightsBuffer.Clear();
        }

        public static bool IsVrmRuntimeReady(Vrm10Instance vrmInstance)
        {
            return Application.isPlaying && vrmInstance != null && vrmInstance.Vrm != null &&
                   vrmInstance.enabled && vrmInstance.Runtime != null && vrmInstance.Runtime.Expression != null;
        }

        public static string NormalizeEmotionName(string emotion)
        {
            string clean = string.IsNullOrWhiteSpace(emotion) ? "neutral" : emotion.Trim().ToLowerInvariant();
            return ValidEmotions.Contains(clean) ? clean : "neutral";
        }

        public static string NormalizeVisemeName(string vowel)
        {
            if (string.IsNullOrWhiteSpace(vowel)) return null;
            string trimmed = vowel.Trim().ToLowerInvariant();
            return ValidVisemes.Contains(trimmed) ? trimmed : null;
        }

        public static bool IsBlinkSuppressedEmotion(string emotion)
        {
            return string.Equals(emotion, "happy", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(emotion, "relaxed", StringComparison.OrdinalIgnoreCase);
        }

        public void EnsureVrmExpressionCache(Vrm10Instance vrmInstance)
        {
            if (vrmInstance == null || vrmInstance.Vrm == null || vrmInstance.Vrm.Expression == null)
            {
                if (_cachedVrmKeysOwner != null || _vrmRuntimeExpressionKeys.Count > 0 || _customMorphBindingCache.Count > 0)
                {
                    _vrmRuntimeExpressionKeys.Clear();
                    _customMorphBindingCache.Clear();
                    _cachedVrmKeysOwner = null;
                }
                _vrmCacheBuilt = true;
                return;
            }
            if (_vrmCacheBuilt && _cachedVrmKeysOwner == vrmInstance)
            {
                return;
            }

            _cachedVrmKeysOwner = vrmInstance;
            _vrmCacheBuilt = true;
            _vrmRuntimeExpressionKeys.Clear();
            _customMorphBindingCache.Clear();

            var exprObj = vrmInstance.Vrm.Expression;
            foreach (var pair in exprObj.Clips)
            {
                if (pair.Clip == null) continue;
                ExpressionKey key = pair.Preset == ExpressionPreset.custom
                    ? GetOrCreateCustomExpressionKey(pair.Clip.name)
                    : GetPresetExpressionKey(pair.Preset);
                _vrmRuntimeExpressionKeys.Add(key);
            }

            if (exprObj.CustomClips != null)
            {
                Transform rootTf = vrmInstance.transform;
                for (int c = 0; c < exprObj.CustomClips.Count; c++)
                {
                    VRM10Expression clip = exprObj.CustomClips[c];
                    if (clip == null || string.IsNullOrEmpty(clip.name)) continue;
                    ExpressionKey customKey = GetOrCreateCustomExpressionKey(clip.name);
                    _vrmRuntimeExpressionKeys.Add(customKey);

                    if (clip.MorphTargetBindings == null || clip.MorphTargetBindings.Length == 0) continue;
                    var resolved = new List<CachedMorphBinding>(clip.MorphTargetBindings.Length);
                    for (int b = 0; b < clip.MorphTargetBindings.Length; b++)
                    {
                        MorphTargetBinding binding = clip.MorphTargetBindings[b];
                        Transform targetTf = string.IsNullOrEmpty(binding.RelativePath)
                            ? rootTf
                            : rootTf.Find(binding.RelativePath);
                        SkinnedMeshRenderer smr = targetTf != null ? targetTf.GetComponent<SkinnedMeshRenderer>() : null;
                        if (smr != null && smr.sharedMesh != null &&
                            binding.Index >= 0 && binding.Index < smr.sharedMesh.blendShapeCount)
                        {
                            resolved.Add(new CachedMorphBinding
                            {
                                smr = smr,
                                index = binding.Index,
                                weight = binding.Weight
                            });
                        }
                    }
                    if (resolved.Count > 0)
                    {
                        _customMorphBindingCache[clip.name] = resolved.ToArray();
                    }
                }
            }
        }

        public string SetExpression(
            string emotion,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            string clean = NormalizeEmotionName(emotion);
            ApplyAllEmotionWeightsImmediate(clean, vrmInstance, characterMesh, characterMeshes);
            return clean;
        }

        public string BeginTransitionExpression(string emotion, float blendSeconds = 0.16f)
        {
            string clean = NormalizeEmotionName(emotion);
            _expressionBlendSeconds = Mathf.Clamp(blendSeconds, 0.04f, 0.8f);
            return clean;
        }

        public void ApplyAllEmotionWeightsImmediate(
            string cleanEmotion,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            foreach (var kvp in EmotionBlendShapeMap)
            {
                float weight01 = string.Equals(kvp.Key, cleanEmotion, StringComparison.OrdinalIgnoreCase) ? 1f : 0f;
                _currentEmotionWeights[kvp.Key] = weight01;
                ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, weight01, vrmInstance, characterMesh, characterMeshes);
            }

            if (IsBlinkSuppressedEmotion(cleanEmotion))
            {
                _currentBlinkWeight = 0f;
                _currentBlinkLeftExtra = 0f;
                _currentBlinkRightExtra = 0f;
                ApplyBlinkWeights(0f, vrmInstance, characterMesh, characterMeshes);
            }
            else
            {
                FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);
            }
        }

        public void StepExpressionBlending(
            float dt,
            string currentEmotion,
            bool isSpeaking,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (dt <= 1e-6f) return;

            float alpha = 1f - Mathf.Exp(-dt / Mathf.Max(0.04f, _expressionBlendSeconds));
            bool addSpeechWarmth = isSpeaking && string.Equals(currentEmotion, "neutral", StringComparison.OrdinalIgnoreCase);

            bool anyEmotionUpdated = false;
            foreach (var kvp in EmotionBlendShapeMap)
            {
                float goal = string.Equals(kvp.Key, currentEmotion, StringComparison.OrdinalIgnoreCase) ? 1f : 0f;
                if (addSpeechWarmth && string.Equals(kvp.Key, "relaxed", StringComparison.OrdinalIgnoreCase))
                {
                    goal = 0.14f;
                }

                float cur = _currentEmotionWeights.TryGetValue(kvp.Key, out float existing) ? existing : 0f;
                bool itemChanged = false;
                if (Mathf.Abs(cur - goal) > 0.001f)
                {
                    cur = Mathf.Lerp(cur, goal, alpha);
                    if (Mathf.Abs(cur - goal) < 0.002f) cur = goal;
                    _currentEmotionWeights[kvp.Key] = cur;
                    itemChanged = true;
                }

                if (itemChanged || addSpeechWarmth)
                {
                    anyEmotionUpdated = true;
                    ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, cur, vrmInstance, characterMesh, characterMeshes);
                }
            }

            if (IsBlinkSuppressedEmotion(currentEmotion) && _currentBlinkWeight > 0f)
            {
                _currentBlinkWeight = 0f;
                _currentBlinkLeftExtra = 0f;
                _currentBlinkRightExtra = 0f;
                ApplyBlinkWeights(0f, vrmInstance, characterMesh, characterMeshes);
            }
            else if (anyEmotionUpdated)
            {
                FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);
            }
        }

        public void SetBlinkWeight(
            float weight01,
            string currentEmotion,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            float clamped = (!float.IsNaN(weight01) && !float.IsInfinity(weight01)) ? Mathf.Clamp01(weight01) : 0f;
            _currentBlinkWeight = clamped;

            if (IsBlinkSuppressedEmotion(currentEmotion))
            {
                ApplyBlinkWeights(0f, vrmInstance, characterMesh, characterMeshes);
                return;
            }

            ApplyBlinkWeights(clamped, vrmInstance, characterMesh, characterMeshes);
        }

        public void StepSaccadeMicroBlinkOverlay(
            MiyukiIkController ikController,
            string currentEmotion,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (ikController == null || IsBlinkSuppressedEmotion(currentEmotion)) return;
            float saccadeBlink = ikController.CurrentSaccadeMicroBlinkWeight;
            if (saccadeBlink > _currentBlinkWeight && saccadeBlink > 0.002f)
            {
                ApplyBlinkWeights(Mathf.Clamp01(saccadeBlink), vrmInstance, characterMesh, characterMeshes);
            }
            else if (_currentBlinkWeight > 0.002f)
            {
                ApplyBlinkWeights(_currentBlinkWeight, vrmInstance, characterMesh, characterMeshes);
            }
            else
            {
                FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes, _currentBlinkWeight);
            }
        }

        public float StepDoubleBlinkStateMachine(
            float dt,
            string currentEmotion,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (IsBlinkSuppressedEmotion(currentEmotion))
            {
                _isDoubleBlinking = false;
                _isSecondBlinkPending = false;
                _inSecondBlink = false;
                _doubleBlinkElapsed = 0f;
                _doubleBlinkGapRemaining = 0f;
                _currentBlinkWeight = 0f;
                ApplyBlinkWeights(0f, vrmInstance, characterMesh, characterMeshes);
                return 0f;
            }

            float drowsyRatio = Mathf.Clamp01((_blinkCadenceMultiplier - 1.0f) / 0.65f);
            float blinkDuration = 0.14f * Mathf.Lerp(1.0f, 1.48f, drowsyRatio);
            const float doubleBlinkGap = 0.085f;
            const double doubleBlinkProbability = 0.18;

            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            if (_isSecondBlinkPending)
            {
                _doubleBlinkGapRemaining -= safeDt;
                if (_doubleBlinkGapRemaining > 0f)
                {
                    _currentBlinkWeight = 0f;
                    ApplyBlinkWeights(0f, vrmInstance, characterMesh, characterMeshes);
                    return 0f;
                }
                _isSecondBlinkPending = false;
                _isDoubleBlinking = true;
                _inSecondBlink = true;
                _doubleBlinkElapsed = 0f;
                _currentBlinkWeight = 0.05f;
                ApplyBlinkWeights(0.05f, vrmInstance, characterMesh, characterMeshes);
                return 0.05f;
            }

            if (_isDoubleBlinking)
            {
                _doubleBlinkElapsed += safeDt;
                if (_doubleBlinkElapsed >= blinkDuration)
                {
                    _isDoubleBlinking = false;
                    _doubleBlinkElapsed = 0f;
                    _currentBlinkWeight = 0f;
                    ApplyBlinkWeights(0f, vrmInstance, characterMesh, characterMeshes);
                    if (!_inSecondBlink && _blinkRng.NextDouble() < doubleBlinkProbability)
                    {
                        _isSecondBlinkPending = true;
                        _doubleBlinkGapRemaining = doubleBlinkGap;
                    }
                    else
                    {
                        _inSecondBlink = false;
                        _doubleBlinkGapRemaining = 0f;
                        _doubleBlinkCountdown = (2.4f + (float)_blinkRng.NextDouble() * (5.8f - 2.4f)) / Mathf.Clamp(_blinkCadenceMultiplier, 0.85f, 1.65f);
                    }
                    return 0f;
                }

                float t = Mathf.Clamp01(_doubleBlinkElapsed / blinkDuration);
                float w = Mathf.Sin(t * Mathf.PI);
                _currentBlinkWeight = w;
                ApplyBlinkWeights(w, vrmInstance, characterMesh, characterMeshes);
                return w;
            }

            _doubleBlinkCountdown -= safeDt;
            if (_doubleBlinkCountdown <= 0f)
            {
                _isDoubleBlinking = true;
                _isSecondBlinkPending = false;
                _inSecondBlink = false;
                _doubleBlinkGapRemaining = 0f;
                _doubleBlinkElapsed = 0f;
                _currentBlinkWeight = 0.05f;
                ApplyBlinkWeights(0.05f, vrmInstance, characterMesh, characterMeshes);
                return 0.05f;
            }

            return _currentBlinkWeight;
        }

        private void ApplyBlinkWeights(
            float weight01,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            ApplyPresetExpressionWeight(ExpressionPreset.blink, BlinkFallbackShapeNames, weight01, vrmInstance, characterMesh, characterMeshes);
            FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes, weight01);
        }

        public void SetViseme(
            string vowel,
            float weight,
            string currentEmotion,
            bool isSpeaking,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            _useCoarticulatedVisemes = false;
            _useSpeechArticulation = false;
            _pendingSpeechCleanupOnLegacySwitch = false;
            _speechDamper.Reset();
            _activeSpeechFrame = default;
            ClearTier3SpeechProsodyAccents(vrmInstance, characterMesh, characterMeshes);
            ClearHybridArkitSpeechIfTouched(vrmInstance, characterMesh, characterMeshes);
            string cleanVowel = NormalizeVisemeName(vowel);
            float safeWeight = (!float.IsNaN(weight) && !float.IsInfinity(weight))
                ? Mathf.Clamp01(weight)
                : 0.85f;

            _visemeDamper.SetImmediate(cleanVowel, cleanVowel != null ? safeWeight : 0f);
            ApplyVisemeMapImmediate(cleanVowel, safeWeight, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes);
        }

        public void SetCoarticulatedVisemeTarget(string vowel, float weight = 0.85f)
        {
            if (_useSpeechArticulation || !_activeSpeechFrame.IsNearZero() ||
                _hybridArkitSpeechTouchedShapes.Count > 0 ||
                _appliedSpeechMicroAccentLastFrame || _appliedSpeechSurprisedBoostLastFrame)
            {
                _speechDamper.Reset();
                _activeSpeechFrame = default;
                _speechSurprisedAccent = 0f;
                _speechPoutAccent = 0f;
                _speechBreathYawnAccent = 0f;
                _pendingSpeechCleanupOnLegacySwitch = true;
            }
            _useSpeechArticulation = false;
            _speechDamper.ClearTarget();
            string cleanVowel = NormalizeVisemeName(vowel);
            float safeWeight = (!float.IsNaN(weight) && !float.IsInfinity(weight))
                ? Mathf.Clamp01(weight)
                : 0.85f;
            _visemeDamper.SetTarget(cleanVowel, cleanVowel != null ? safeWeight : 0f);
            _useCoarticulatedVisemes = true;
        }

        /// <summary>
        /// Sets the active 23-channel ARKit-52 speech &amp; micro-expression co-articulation target (U8).
        /// </summary>
        public void SetSpeechArticulationTarget(in SpeechArticulationFrame frame)
        {
            _useCoarticulatedVisemes = false;
            _pendingSpeechCleanupOnLegacySwitch = false;
            _visemeDamper.SetTarget(null, 0f);
            _speechDamper.SetTarget(in frame);
            _useSpeechArticulation = true;
        }

        public void OnSpeakingChanged(
            bool isSpeaking,
            string currentEmotion,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (!isSpeaking)
            {
                _visemeDamper.SetTarget(null, 0f);
                _speechDamper.ClearTarget();
                if (!_useCoarticulatedVisemes && !_useSpeechArticulation)
                {
                    SetViseme(null, 0f, currentEmotion, false, vrmInstance, characterMesh, characterMeshes);
                }
            }
        }

        private void ApplyVisemeMapImmediate(
            string cleanVowel,
            float safeWeight,
            string currentEmotion,
            bool isSpeaking,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            float aaW = 0f, ihW = 0f, ouW = 0f, eeW = 0f, ohW = 0f;
            foreach (var kvp in VisemeBlendShapeMap)
            {
                float w01 = (cleanVowel != null && string.Equals(kvp.Key, cleanVowel, StringComparison.OrdinalIgnoreCase))
                    ? safeWeight
                    : 0f;

                if (string.Equals(kvp.Key, "aa", StringComparison.OrdinalIgnoreCase)) aaW = w01;
                else if (string.Equals(kvp.Key, "ih", StringComparison.OrdinalIgnoreCase)) ihW = w01;
                else if (string.Equals(kvp.Key, "ou", StringComparison.OrdinalIgnoreCase)) ouW = w01;
                else if (string.Equals(kvp.Key, "ee", StringComparison.OrdinalIgnoreCase)) eeW = w01;
                else if (string.Equals(kvp.Key, "oh", StringComparison.OrdinalIgnoreCase)) ohW = w01;

                _currentVisemeWeights[kvp.Key] = w01;
                ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, w01, vrmInstance, characterMesh, characterMeshes);
            }

            UpdateCoupledJawAndCheekWeights(aaW, ihW, ouW, eeW, ohW, currentEmotion, isSpeaking);
            FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);
        }

        public void StepVisemeCoarticulation(
            float dt,
            string currentEmotion,
            bool isSpeaking,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes,
            bool isAsmrHeadRest = false)
        {
            if (dt <= 1e-6f) return;

            if (_useSpeechArticulation)
            {
                StepArkit52SpeechCoarticulation(dt, currentEmotion, isSpeaking, isAsmrHeadRest, vrmInstance, characterMesh, characterMeshes);
                return;
            }

            if (_pendingSpeechCleanupOnLegacySwitch)
            {
                _pendingSpeechCleanupOnLegacySwitch = false;
                ClearTier3SpeechProsodyAccents(vrmInstance, characterMesh, characterMeshes);
                ClearHybridArkitSpeechIfTouched(vrmInstance, characterMesh, characterMeshes);
                FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);
            }

            if (!_useCoarticulatedVisemes) return;

            _visemeDamper.Step(dt, _visemeWeightsOut);
            bool anyActive = false;
            float aaW = 0f, ihW = 0f, ouW = 0f, eeW = 0f, ohW = 0f;

            foreach (var kvp in VisemeBlendShapeMap)
            {
                float w01 = _visemeWeightsOut.TryGetValue(kvp.Key, out float val) ? val : 0f;
                if (w01 > 0.002f) anyActive = true;

                if (string.Equals(kvp.Key, "aa", StringComparison.OrdinalIgnoreCase)) aaW = w01;
                else if (string.Equals(kvp.Key, "ih", StringComparison.OrdinalIgnoreCase)) ihW = w01;
                else if (string.Equals(kvp.Key, "ou", StringComparison.OrdinalIgnoreCase)) ouW = w01;
                else if (string.Equals(kvp.Key, "ee", StringComparison.OrdinalIgnoreCase)) eeW = w01;
                else if (string.Equals(kvp.Key, "oh", StringComparison.OrdinalIgnoreCase)) ohW = w01;

                _currentVisemeWeights[kvp.Key] = w01;
                ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, w01, vrmInstance, characterMesh, characterMeshes);
            }

            UpdateCoupledJawAndCheekWeights(aaW, ihW, ouW, eeW, ohW, currentEmotion, isSpeaking);
            FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);

            if (!isSpeaking && !anyActive)
            {
                _useCoarticulatedVisemes = false;
                _coupledJawOpenWeight = 0f;
                _coupledCheekSmileWeight = 0f;
            }
        }

        private void StepArkit52SpeechCoarticulation(
            float dt,
            string currentEmotion,
            bool isSpeaking,
            bool isAsmrHeadRest,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            SpeechArticulationFrame raw = _speechDamper.Step(dt);
            SpeechArticulationFrame scaled = SpeechArticulationFrame.ScaleForProfile(in raw, _renderProfile, isAsmrHeadRest, currentEmotion);
            _activeSpeechFrame = scaled;

            EnsureArkit52FallbackDetection(vrmInstance, characterMesh, characterMeshes);
            bool hasHybridArkitSpeech = !_hasArkit52Fallback && _detectedArkit52Count > 0 &&
                                        HasAnyArkitSpeechMouthShape(characterMesh, characterMeshes);

            _currentVisemeWeights["aa"] = scaled.Aa;
            _currentVisemeWeights["ih"] = scaled.Ih;
            _currentVisemeWeights["ou"] = scaled.Ou;
            _currentVisemeWeights["ee"] = scaled.Ee;
            _currentVisemeWeights["oh"] = scaled.Oh;

            if (_hasArkit52Fallback)
            {
                // Tier 1: Pure ARKit-52 avatar — FlushArkit52FallbackIfActive writes all 23 speech+prosody channels directly
                FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);
            }
            else if (hasHybridArkitSpeech)
            {
                // Tier 2: Hybrid VRM10 + ARKit-52 avatar — zero VRM10 vowels to avoid double-driving and flush ARKit speech shapes
                foreach (var kvp in VisemeBlendShapeMap)
                {
                    ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
                }
                FlushHybridArkit52Speech(in scaled, vrmInstance, characterMesh, characterMeshes);
            }
            else
            {
                // Tier 3: VRM10 + Custom Micro-Expressions (shiba_miyuki.vrm) — simultaneous multi-vowel chord + subtle prosody accents
                foreach (var kvp in VisemeBlendShapeMap)
                {
                    float w01 = _currentVisemeWeights.TryGetValue(kvp.Key, out float val) ? val : 0f;
                    ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, w01, vrmInstance, characterMesh, characterMeshes);
                }
                ApplyTier3SpeechProsodyAccents(in scaled, currentEmotion, isAsmrHeadRest, vrmInstance, characterMesh, characterMeshes);
            }

            bool negativeMood = string.Equals(currentEmotion, "angry", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(currentEmotion, "sad", StringComparison.OrdinalIgnoreCase);
            _coupledJawOpenWeight = (isSpeaking || !scaled.IsNearZero()) ? scaled.JawOpen * 0.16f : 0f;
            _coupledCheekSmileWeight = ((isSpeaking || !scaled.IsNearZero()) && !negativeMood) ? scaled.CheekSquint * 0.40f : 0f;

            if (!isSpeaking && raw.IsNearZero())
            {
                _useSpeechArticulation = false;
                _activeSpeechFrame = default;
                _coupledJawOpenWeight = 0f;
                _coupledCheekSmileWeight = 0f;
                ClearTier3SpeechProsodyAccents(vrmInstance, characterMesh, characterMeshes);
                ClearHybridArkitSpeechIfTouched(vrmInstance, characterMesh, characterMeshes);
                if (_hasArkit52Fallback)
                {
                    FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);
                }
            }
        }

        private void ApplyTier3SpeechProsodyAccents(
            in SpeechArticulationFrame scaled,
            string currentEmotion,
            bool isAsmrHeadRest,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            bool negativeMood = string.Equals(currentEmotion, "angry", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(currentEmotion, "sad", StringComparison.OrdinalIgnoreCase);

            // Subtle brow/eye emphasis on stressed syllables & questions (suppressed in ASMR or negative mood)
            _speechSurprisedAccent = (!isAsmrHeadRest && !negativeMood)
                ? Mathf.Min(0.16f, Mathf.Max(scaled.BrowInnerUp, scaled.BrowOuterUp) * 0.38f)
                : 0f;
            if (_speechSurprisedAccent > 0.005f)
            {
                float baseSurprised = _currentEmotionWeights.TryGetValue("surprised", out float sw) ? sw : 0f;
                float effSurprised = Mathf.Max(baseSurprised, _speechSurprisedAccent);
                ApplyPresetExpressionWeight(EmotionBlendShapeMap["surprised"].preset, EmotionBlendShapeMap["surprised"].shapeNames, effSurprised, vrmInstance, characterMesh, characterMeshes);
                _appliedSpeechSurprisedBoostLastFrame = true;
            }
            else if (_appliedSpeechSurprisedBoostLastFrame)
            {
                float baseSurprised = _currentEmotionWeights.TryGetValue("surprised", out float sw) ? sw : 0f;
                ApplyPresetExpressionWeight(EmotionBlendShapeMap["surprised"].preset, EmotionBlendShapeMap["surprised"].shapeNames, baseSurprised, vrmInstance, characterMesh, characterMeshes);
                _appliedSpeechSurprisedBoostLastFrame = false;
            }

            // Custom micro-expression co-articulation (read raw base from _microExpressionWeights so decay never latches!)
            float speechSmile = !negativeMood ? Mathf.Min(0.35f, scaled.CheekSquint * 0.65f) : 0f;
            _speechPoutAccent = !isAsmrHeadRest ? Mathf.Min(0.24f, Mathf.Max(scaled.MouthPress * 0.25f, scaled.MouthRollLower * 0.34f)) : 0f;
            _speechBreathYawnAccent = Mathf.Min(0.14f, scaled.BreathInhale * 0.18f);

            if (speechSmile > 0.005f || _speechPoutAccent > 0.005f || _speechBreathYawnAccent > 0.005f)
            {
                float baseSmile = _microExpressionWeights.TryGetValue("softCatSmile", out float bs) ? bs : 0f;
                float basePout = _microExpressionWeights.TryGetValue("curiousPout", out float bp) ? bp : 0f;
                float baseYawn = _microExpressionWeights.TryGetValue("yawnOpen", out float by) ? by : 0f;
                ApplyCustomExpressionWeight("softCatSmile", Mathf.Max(baseSmile, speechSmile), vrmInstance, characterMesh, characterMeshes);
                ApplyCustomExpressionWeight("curiousPout", Mathf.Max(basePout, _speechPoutAccent), vrmInstance, characterMesh, characterMeshes);
                ApplyCustomExpressionWeight("yawnOpen", Mathf.Max(baseYawn, _speechBreathYawnAccent), vrmInstance, characterMesh, characterMeshes);
                _appliedSpeechMicroAccentLastFrame = true;
            }
            else if (_appliedSpeechMicroAccentLastFrame)
            {
                ClearTier3SpeechProsodyAccents(vrmInstance, characterMesh, characterMeshes);
            }
        }

        private void ClearTier3SpeechProsodyAccents(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            _speechSurprisedAccent = 0f;
            _speechPoutAccent = 0f;
            _speechBreathYawnAccent = 0f;
            if (_appliedSpeechSurprisedBoostLastFrame)
            {
                float baseSurprised = _currentEmotionWeights.TryGetValue("surprised", out float sw) ? sw : 0f;
                ApplyPresetExpressionWeight(EmotionBlendShapeMap["surprised"].preset, EmotionBlendShapeMap["surprised"].shapeNames, baseSurprised, vrmInstance, characterMesh, characterMeshes);
                _appliedSpeechSurprisedBoostLastFrame = false;
            }
            if (_appliedSpeechMicroAccentLastFrame)
            {
                float baseSmile = _microExpressionWeights.TryGetValue("softCatSmile", out float bs) ? bs : 0f;
                float basePout = _microExpressionWeights.TryGetValue("curiousPout", out float bp) ? bp : 0f;
                float baseYawn = _microExpressionWeights.TryGetValue("yawnOpen", out float by) ? by : 0f;
                ApplyCustomExpressionWeight("softCatSmile", baseSmile, vrmInstance, characterMesh, characterMeshes);
                ApplyCustomExpressionWeight("curiousPout", basePout, vrmInstance, characterMesh, characterMeshes);
                ApplyCustomExpressionWeight("yawnOpen", baseYawn, vrmInstance, characterMesh, characterMeshes);
                _appliedSpeechMicroAccentLastFrame = false;
            }
        }

        /// <summary>
        /// Deterministic blend arbiter between Webcam face mocap (U5, including full ARKit-52)
        /// and live TTS/Singing speech (U8). Drives native ARKit-52 directly on Tier 1/2 avatars
        /// and synthesizes smoothly onto VRM 1.0 presets + micro-expressions on Tier 3 (shiba_miyuki.vrm).
        /// </summary>
        public void ArbitrateLivePoseWithSpeech(
            float dt,
            Dictionary<string, float> webcamWeights,
            string currentEmotion,
            bool isSpeaking,
            bool isAsmrHeadRest,
            Dictionary<string, float> outBlendedWeights,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes,
            IReadOnlyDictionary<string, float> webcamArkit52 = null)
        {
            SpeechArticulationFrame speechFrame = default;
            if (_useSpeechArticulation)
            {
                SpeechArticulationFrame raw = _speechDamper.Step(dt);
                speechFrame = SpeechArticulationFrame.ScaleForProfile(in raw, _renderProfile, isAsmrHeadRest, currentEmotion);
                _activeSpeechFrame = speechFrame;
                if (!isSpeaking && raw.IsNearZero())
                {
                    _useSpeechArticulation = false;
                    _activeSpeechFrame = default;
                }
            }
            else if (_useCoarticulatedVisemes)
            {
                _visemeDamper.Step(dt, _visemeWeightsOut);
                speechFrame = new SpeechArticulationFrame
                {
                    Aa = _visemeWeightsOut.TryGetValue("aa", out float vAa) ? vAa : 0f,
                    Ih = _visemeWeightsOut.TryGetValue("ih", out float vIh) ? vIh : 0f,
                    Ou = _visemeWeightsOut.TryGetValue("ou", out float vOu) ? vOu : 0f,
                    Ee = _visemeWeightsOut.TryGetValue("ee", out float vEe) ? vEe : 0f,
                    Oh = _visemeWeightsOut.TryGetValue("oh", out float vOh) ? vOh : 0f
                };
                speechFrame.JawOpen = Mathf.Clamp01(speechFrame.Aa * 0.78f + speechFrame.Oh * 0.50f);
                _activeSpeechFrame = speechFrame;
                if (!isSpeaking && speechFrame.IsNearZero())
                {
                    _useCoarticulatedVisemes = false;
                    _activeSpeechFrame = default;
                }
            }

            _facialArbiter.ArbitrateWebcamWithSpeech(webcamWeights, in speechFrame, dt, isSpeaking, outBlendedWeights);
            float dom = _facialArbiter.SpeechDominance01;

            EnsureArkit52FallbackDetection(vrmInstance, characterMesh, characterMeshes);
            bool hasLiveArkitInput = webcamArkit52 != null && webcamArkit52.Count > 0;
            if (hasLiveArkitInput)
            {
                FacialBlendArbiter.ArbitrateArkit52WithDominance(webcamArkit52, in speechFrame, dom, _liveArkit52WeightsBuffer);
                // Tier 3 (VRM10/VRoid without native ARKit-52 morphs): synthesize rich VRM presets + micro-expressions
                if (_detectedArkit52Count <= 0 && outBlendedWeights != null)
                {
                    Arkit52BlendShapeRemapper.SynthesizeVrmPresetsFromArkit52(_liveArkit52WeightsBuffer, _liveArkitVrmSynthScratch);
                    foreach (var kvp in _liveArkitVrmSynthScratch)
                    {
                        bool isViseme = ValidVisemes.Contains(kvp.Key);
                        if (isViseme && dom > 0.01f)
                        {
                            // Preserve speech dominance on mouth visemes during live TTS
                            float speechVis = kvp.Key switch
                            {
                                "aa" => speechFrame.Aa,
                                "ih" => speechFrame.Ih,
                                "ou" => speechFrame.Ou,
                                "ee" => speechFrame.Ee,
                                "oh" => speechFrame.Oh,
                                _ => 0f
                            };
                            outBlendedWeights[kvp.Key] = Mathf.Clamp01(Mathf.Lerp(kvp.Value, speechVis, dom));
                        }
                        else if (!outBlendedWeights.TryGetValue(kvp.Key, out float cur) || kvp.Value > cur)
                        {
                            outBlendedWeights[kvp.Key] = kvp.Value;
                        }
                    }
                }
            }
            else if (_hasActiveLiveArkit52)
            {
                ClearLiveArkit52IfActive(vrmInstance, characterMesh, characterMeshes);
            }

            bool hasHybridArkitSpeech = !_hasArkit52Fallback && _detectedArkit52Count > 0 &&
                                        HasAnyArkitSpeechMouthShape(characterMesh, characterMeshes);
            bool driveHybridSpeech = hasHybridArkitSpeech && dom > 0.01f && !speechFrame.IsNearZero();

            // Prevent Tier 2 double-driving: attenuate VRM10 vowels when direct ARKit52 owns the mouth
            bool driveDirectArkit52 = hasLiveArkitInput && _detectedArkit52Count > 0;
            if ((driveHybridSpeech || driveDirectArkit52) && outBlendedWeights != null)
            {
                float vrmScale = driveDirectArkit52 ? 0f : (1f - dom);
                if (outBlendedWeights.TryGetValue("aa", out float bAa)) outBlendedWeights["aa"] = bAa * vrmScale;
                if (outBlendedWeights.TryGetValue("ih", out float bIh)) outBlendedWeights["ih"] = bIh * vrmScale;
                if (outBlendedWeights.TryGetValue("ou", out float bOu)) outBlendedWeights["ou"] = bOu * vrmScale;
                if (outBlendedWeights.TryGetValue("ee", out float bEe)) outBlendedWeights["ee"] = bEe * vrmScale;
                if (outBlendedWeights.TryGetValue("oh", out float bOh)) outBlendedWeights["oh"] = bOh * vrmScale;
            }

            _livePoseDirectSpeechBlend = dom;
            try
            {
                ApplyDanceFacialWeights(outBlendedWeights, vrmInstance, characterMesh, characterMeshes);
            }
            finally
            {
                _livePoseDirectSpeechBlend = -1f;
            }

            if (driveDirectArkit52)
            {
                _hasActiveLiveArkit52 = true;
                ApplyFullArkit52MapToMeshesAndVrm(_liveArkit52WeightsBuffer, vrmInstance, characterMesh, characterMeshes);
            }
            else if (hasHybridArkitSpeech)
            {
                if (driveHybridSpeech)
                {
                    SpeechArticulationFrame domScaled = SpeechArticulationFrame.ScaleAll(in speechFrame, dom);
                    FlushHybridArkit52Speech(in domScaled, vrmInstance, characterMesh, characterMeshes);
                }
                else
                {
                    ClearHybridArkitSpeechIfTouched(vrmInstance, characterMesh, characterMeshes);
                }
            }
        }

        public bool SampleActiveSpeechVisemesForDance(
            float dt,
            Dictionary<string, float> outWeights,
            string currentEmotion,
            bool isSpeaking,
            MiyukiAvatarPoseCompositor poseCompositor,
            Vrm10Instance vrmInstance = null,
            SkinnedMeshRenderer characterMesh = null,
            SkinnedMeshRenderer[] characterMeshes = null)
        {
            if (outWeights == null) return false;
            outWeights.Clear();
            if (_hybridArkitSpeechTouchedShapes.Count > 0)
            {
                ClearHybridArkitSpeechIfTouched(vrmInstance, characterMesh, characterMeshes);
            }
            if (!isSpeaking && !_useCoarticulatedVisemes && !_useSpeechArticulation)
            {
                return false;
            }

            float aa, ih, ou, ee, oh;
            bool anyActive = isSpeaking;
            if (_useSpeechArticulation)
            {
                SpeechArticulationFrame raw = _speechDamper.Step(dt);
                SpeechArticulationFrame scaled = SpeechArticulationFrame.ScaleForProfile(in raw, _renderProfile, isAsmrWhisper: false, currentEmotion);
                _activeSpeechFrame = scaled;
                aa = scaled.Aa; ih = scaled.Ih; ou = scaled.Ou; ee = scaled.Ee; oh = scaled.Oh;
                outWeights["aa"] = aa;
                outWeights["ih"] = ih;
                outWeights["ou"] = ou;
                outWeights["ee"] = ee;
                outWeights["oh"] = oh;
                if (!raw.IsNearZero())
                {
                    anyActive = true;
                }
                else if (!isSpeaking)
                {
                    _useSpeechArticulation = false;
                    _activeSpeechFrame = default;
                    _coupledJawOpenWeight = 0f;
                    _coupledCheekSmileWeight = 0f;
                    return false;
                }
            }
            else
            {
                _visemeDamper.Step(dt, outWeights);
                aa = outWeights.TryGetValue("aa", out float vAa) ? vAa : 0f;
                ih = outWeights.TryGetValue("ih", out float vIh) ? vIh : 0f;
                ou = outWeights.TryGetValue("ou", out float vOu) ? vOu : 0f;
                ee = outWeights.TryGetValue("ee", out float vEe) ? vEe : 0f;
                oh = outWeights.TryGetValue("oh", out float vOh) ? vOh : 0f;
                if (aa > 0.002f || ih > 0.002f || ou > 0.002f || ee > 0.002f || oh > 0.002f)
                {
                    anyActive = true;
                }
                else if (!isSpeaking)
                {
                    _useCoarticulatedVisemes = false;
                    _coupledJawOpenWeight = 0f;
                    _coupledCheekSmileWeight = 0f;
                    return false;
                }
            }

            UpdateCoupledJawAndCheekWeights(aa, ih, ou, ee, oh, currentEmotion, isSpeaking);
            ApplyCoupledJawAndHeadSyllableMotion(poseCompositor, isAsmrHeadRest: false);
            return anyActive;
        }

        private void UpdateCoupledJawAndCheekWeights(
            float aa, float ih, float ou, float ee, float oh,
            string currentEmotion,
            bool isSpeaking)
        {
            float jawEnergy = Mathf.Clamp01(aa * 1.00f + oh * 0.78f + ee * 0.45f + ih * 0.30f + ou * 0.32f);
            float smileEnergy = Mathf.Clamp01(ih * 0.78f + ee * 0.88f + aa * 0.24f + oh * 0.14f);

            bool negativeMood = string.Equals(currentEmotion, "angry", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(currentEmotion, "sad", StringComparison.OrdinalIgnoreCase);

            _coupledJawOpenWeight = isSpeaking ? jawEnergy * 0.14f : 0f;
            _coupledCheekSmileWeight = (isSpeaking && !negativeMood) ? smileEnergy * 0.24f : 0f;
        }

        public void ApplyCoupledJawAndHeadSyllableMotion(MiyukiAvatarPoseCompositor poseCompositor, bool isAsmrHeadRest = false)
        {
            if (poseCompositor == null) return;
            float jawScale = isAsmrHeadRest ? 0.55f : 1.0f;
            float headScale = isAsmrHeadRest ? 0.12f : 1.0f;
            if (poseCompositor.JawBone != null && _coupledJawOpenWeight > 0.001f)
            {
                poseCompositor.ApplyWorldAlignedDeltaRotation(poseCompositor.JawBone, _coupledJawOpenWeight * 22f * jawScale, 0f);
            }
            if (poseCompositor.HeadBone != null && _coupledJawOpenWeight > 0.002f)
            {
                poseCompositor.ApplyWorldAlignedDeltaRotation(poseCompositor.HeadBone, _coupledJawOpenWeight * 5.2f * headScale, 0f);
            }
        }

        public void SetBodyProportions(
            float bust, float waist, float hip, float thigh,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            _currentBust = ClampProportion(bust);
            _currentWaist = ClampProportion(waist);
            _currentHip = ClampProportion(hip);
            _currentThigh = ClampProportion(thigh);

            ApplyBlendShapeWeightToAllMeshes("Body_Bust_Size", _currentBust * 100f, characterMesh, characterMeshes);
            ApplyBlendShapeWeightToAllMeshes("Body_Waist_Slim", _currentWaist * 100f, characterMesh, characterMeshes);
            ApplyBlendShapeWeightToAllMeshes("Body_Hip_Width", _currentHip * 100f, characterMesh, characterMeshes);
            ApplyBlendShapeWeightToAllMeshes("Body_Thigh_Full", _currentThigh * 100f, characterMesh, characterMeshes);
        }

        private static float ClampProportion(float val)
        {
            if (float.IsNaN(val) || float.IsInfinity(val)) return 0f;
            return Mathf.Clamp(val, 0f, 1.5f);
        }

        public void SetMicroExpression(
            string expressionName,
            float weight01,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (string.IsNullOrWhiteSpace(expressionName)) return;
            string clean = expressionName.Trim();
            if (!ValidMicroExpressions.Contains(clean)) return;
            float w = (!float.IsNaN(weight01) && !float.IsInfinity(weight01)) ? Mathf.Clamp01(weight01) : 0f;
            _microExpressionWeights[clean] = w;
            _effectiveMicroExpressionWeights[clean] = w;
            ApplyCustomExpressionWeight(clean, w, vrmInstance, characterMesh, characterMeshes);
            FlushArkit52MicroExpressions(vrmInstance, characterMesh, characterMeshes);
        }

        public void ClearMicroExpressions(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes,
            Animator characterAnimator,
            MiyukiAvatarPoseCompositor poseCompositor)
        {
            foreach (string name in ValidMicroExpressions)
            {
                _microExpressionWeights[name] = 0f;
                _effectiveMicroExpressionWeights[name] = 0f;
                ApplyCustomExpressionWeight(name, 0f, vrmInstance, characterMesh, characterMeshes);
            }
            FlushArkit52MicroExpressions(vrmInstance, characterMesh, characterMeshes);
            SetAsmrEyeGaze(0f, 0f, vrmInstance, characterMesh, characterMeshes, characterAnimator, poseCompositor);
        }

        public void SetAsmrEyeGaze(
            float upWeight01,
            float convergenceDeg,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes,
            Animator characterAnimator,
            MiyukiAvatarPoseCompositor poseCompositor)
        {
            _asmrLookUpWeight = (!float.IsNaN(upWeight01) && !float.IsInfinity(upWeight01))
                ? Mathf.Clamp01(upWeight01)
                : 0f;
            _asmrConvergenceDeg = (!float.IsNaN(convergenceDeg) && !float.IsInfinity(convergenceDeg))
                ? Mathf.Clamp(convergenceDeg, 0f, 4f)
                : 0f;

            ApplyAsmrLookUpExpression(_asmrLookUpWeight, vrmInstance, characterMesh, characterMeshes);
            if (!Application.isPlaying && poseCompositor != null)
            {
                if ((poseCompositor.LeftEyeBone == null || poseCompositor.RightEyeBone == null) &&
                    characterAnimator != null && characterAnimator.isHuman)
                {
                    poseCompositor.LeftEyeBone ??= characterAnimator.GetBoneTransform(HumanBodyBones.LeftEye);
                    poseCompositor.RightEyeBone ??= characterAnimator.GetBoneTransform(HumanBodyBones.RightEye);
                }
                if (poseCompositor.LeftEyeBone != null && poseCompositor.TryGetRestPose(poseCompositor.LeftEyeBone, out MiyukiBoneRestPose lRest))
                {
                    poseCompositor.LeftEyeBone.localRotation = lRest.localRotation;
                }
                if (poseCompositor.RightEyeBone != null && poseCompositor.TryGetRestPose(poseCompositor.RightEyeBone, out MiyukiBoneRestPose rRest))
                {
                    poseCompositor.RightEyeBone.localRotation = rRest.localRotation;
                }
                ApplyAsmrEyeGazeOverlay(characterAnimator, poseCompositor);
            }
        }

        private void ApplyAsmrLookUpExpression(
            float weight01,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            ApplyPresetExpressionWeight(ExpressionPreset.lookUp, LookUpFallbackShapeNames, weight01, vrmInstance, characterMesh, characterMeshes);
            FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);
        }

        public void ApplyAsmrEyeGazeOverlay(Animator characterAnimator, MiyukiAvatarPoseCompositor poseCompositor)
        {
            if (poseCompositor == null) return;
            if (_asmrLookUpWeight <= 0.001f && _asmrConvergenceDeg <= 0.001f) return;

            if ((poseCompositor.LeftEyeBone == null || poseCompositor.RightEyeBone == null) &&
                characterAnimator != null && characterAnimator.isHuman)
            {
                poseCompositor.LeftEyeBone ??= characterAnimator.GetBoneTransform(HumanBodyBones.LeftEye);
                poseCompositor.RightEyeBone ??= characterAnimator.GetBoneTransform(HumanBodyBones.RightEye);
            }

            float pitchUp = -5.5f * _asmrLookUpWeight;
            if (poseCompositor.LeftEyeBone != null)
            {
                poseCompositor.ApplyWorldAlignedDeltaRotation(poseCompositor.LeftEyeBone, pitchUp, _asmrConvergenceDeg);
            }
            if (poseCompositor.RightEyeBone != null)
            {
                poseCompositor.ApplyWorldAlignedDeltaRotation(poseCompositor.RightEyeBone, pitchUp, -_asmrConvergenceDeg);
            }
        }

        public void SetSeatedDrapeWeights(
            float sitChairWeight01,
            float leanDeskWeight01,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            _sitChairDrapeWeight = (!float.IsNaN(sitChairWeight01) && !float.IsInfinity(sitChairWeight01))
                ? Mathf.Clamp01(sitChairWeight01)
                : 0f;
            _leanDeskDrapeWeight = (!float.IsNaN(leanDeskWeight01) && !float.IsInfinity(leanDeskWeight01))
                ? Mathf.Clamp01(leanDeskWeight01)
                : 0f;
            ApplyCustomExpressionWeight("Sit_Chair_Drape", _sitChairDrapeWeight, vrmInstance, characterMesh, characterMeshes);
            ApplyCustomExpressionWeight("Lean_Desk_Drape", _leanDeskDrapeWeight, vrmInstance, characterMesh, characterMeshes);
        }

        public void OnSeatedModeChanged(
            bool seated,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            _sitChairDrapeWeight = seated ? 1f : 0f;
            if (!seated) _leanDeskDrapeWeight = 0f;
            ApplyCustomExpressionWeight("Sit_Chair_Drape", _sitChairDrapeWeight, vrmInstance, characterMesh, characterMeshes);
            ApplyCustomExpressionWeight("Lean_Desk_Drape", _leanDeskDrapeWeight, vrmInstance, characterMesh, characterMeshes);
        }

        public void RefreshDrapeAndBodyMorphs(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            ApplyCustomExpressionWeight("Sit_Chair_Drape", _sitChairDrapeWeight, vrmInstance, characterMesh, characterMeshes);
            ApplyCustomExpressionWeight("Lean_Desk_Drape", _leanDeskDrapeWeight, vrmInstance, characterMesh, characterMeshes);
            ApplyBlendShapeWeightToAllMeshes("Body_Bust_Size", _currentBust * 100f, characterMesh, characterMeshes);
            ApplyBlendShapeWeightToAllMeshes("Body_Waist_Slim", _currentWaist * 100f, characterMesh, characterMeshes);
            ApplyBlendShapeWeightToAllMeshes("Body_Hip_Width", _currentHip * 100f, characterMesh, characterMeshes);
            ApplyBlendShapeWeightToAllMeshes("Body_Thigh_Full", _currentThigh * 100f, characterMesh, characterMeshes);
        }

        public void ApplyEditorPreviewExpressions(
            bool isSeatedMode,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (isSeatedMode)
            {
                ApplyCustomExpressionWeight("Sit_Chair_Drape", Mathf.Clamp01(_sitChairDrapeWeight > 0.001f ? _sitChairDrapeWeight : 1f), vrmInstance, characterMesh, characterMeshes);
                ApplyCustomExpressionWeight("Lean_Desk_Drape", _leanDeskDrapeWeight, vrmInstance, characterMesh, characterMeshes);
            }
            else
            {
                ApplyCustomExpressionWeight("Sit_Chair_Drape", 0f, vrmInstance, characterMesh, characterMeshes);
                ApplyCustomExpressionWeight("Lean_Desk_Drape", 0f, vrmInstance, characterMesh, characterMeshes);
            }
            foreach (var kvp in _microExpressionWeights)
            {
                _effectiveMicroExpressionWeights[kvp.Key] = kvp.Value;
                ApplyCustomExpressionWeight(kvp.Key, kvp.Value, vrmInstance, characterMesh, characterMeshes);
            }
            FlushArkit52MicroExpressions(vrmInstance, characterMesh, characterMeshes);
        }

        public void StepMicroAndDrapeExpressions(
            bool isSeatedMode,
            float headpatDynamicsWeight,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            StepMicroAndDrapeExpressions(
                isSeatedMode,
                headpatDynamicsWeight,
                default,
                vrmInstance,
                characterMesh,
                characterMeshes);
        }

        public void StepMicroAndDrapeExpressions(
            bool isSeatedMode,
            float headpatDynamicsWeight,
            in TactileFacialOverlay tactileOverlay,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            float baseSoftCat = _microExpressionWeights.TryGetValue("softCatSmile", out float sc) ? sc : 0f;
            float baseSleepy = _microExpressionWeights.TryGetValue("sleepyHalfLid", out float sl) ? sl : 0f;
            float basePout = _microExpressionWeights.TryGetValue("curiousPout", out float cp) ? cp : 0f;
            float baseYawn = _microExpressionWeights.TryGetValue("yawnOpen", out float yo) ? yo : 0f;
            float baseBlush = _microExpressionWeights.TryGetValue("cheekBlush", out float cb) ? cb : 0f;

            // Avoid double-driving ARKit jaw/cheek or injecting yawnOpen eyeBlink on Tier 1/2 direct ARKit speech
            bool directArkitSpeech = _useSpeechArticulation && (_hasArkit52Fallback || _hybridArkitSpeechTouchedShapes.Count > 0);
            float coupledCheekForMicro = directArkitSpeech ? 0f : (_coupledCheekSmileWeight > 0.002f ? _coupledCheekSmileWeight : 0f);
            float coupledJawForMicro = directArkitSpeech ? 0f : (_coupledJawOpenWeight > 0.002f ? _coupledJawOpenWeight : 0f);

            float effSoftCat = Mathf.Clamp01(Mathf.Max(
                coupledCheekForMicro > 0.002f ? Mathf.Clamp01(baseSoftCat + coupledCheekForMicro) : baseSoftCat,
                Mathf.Max(tactileOverlay.SoftCatSmile, _moodSoftCatSmileBias)));
            float effSleepy = Mathf.Max(
                headpatDynamicsWeight > 0.002f ? Mathf.Max(baseSleepy, headpatDynamicsWeight * 0.48f) : baseSleepy,
                _moodSleepyHalfLidBias);
            float effPout = Mathf.Max(basePout, Mathf.Max(tactileOverlay.CuriousPout, _speechPoutAccent));
            float effYawn = Mathf.Max(baseYawn, Mathf.Max(coupledJawForMicro, _speechBreathYawnAccent));
            float effBlush = Mathf.Max(
                baseBlush,
                Mathf.Max(headpatDynamicsWeight * 0.65f, Mathf.Max(tactileOverlay.CheekBlush, _moodCheekBlushBias)));

            _effectiveMicroExpressionWeights["softCatSmile"] = effSoftCat;
            _effectiveMicroExpressionWeights["sleepyHalfLid"] = effSleepy;
            _effectiveMicroExpressionWeights["curiousPout"] = effPout;
            _effectiveMicroExpressionWeights["yawnOpen"] = effYawn;
            _effectiveMicroExpressionWeights["cheekBlush"] = effBlush;

            foreach (var kvp in _microExpressionWeights)
            {
                float w = kvp.Value;
                if (string.Equals(kvp.Key, "sleepyHalfLid", StringComparison.OrdinalIgnoreCase))
                {
                    w = effSleepy;
                }
                else if (string.Equals(kvp.Key, "cheekBlush", StringComparison.OrdinalIgnoreCase))
                {
                    w = effBlush;
                }
                else if (string.Equals(kvp.Key, "curiousPout", StringComparison.OrdinalIgnoreCase))
                {
                    w = effPout;
                }
                else if (string.Equals(kvp.Key, "softCatSmile", StringComparison.OrdinalIgnoreCase))
                {
                    w = effSoftCat;
                }
                else if (string.Equals(kvp.Key, "yawnOpen", StringComparison.OrdinalIgnoreCase))
                {
                    w = effYawn;
                }
                ApplyCustomExpressionWeight(kvp.Key, w, vrmInstance, characterMesh, characterMeshes);
            }

            bool hasMoodMicro = _moodSleepyHalfLidBias > 0.002f || _moodSoftCatSmileBias > 0.002f || _moodCheekBlushBias > 0.002f;
            bool hasTactileMicro = tactileOverlay.CheekBlush > 0.002f || tactileOverlay.CuriousPout > 0.002f || tactileOverlay.SoftCatSmile > 0.002f;
            bool hasSpeechOrCoupledMicro = coupledCheekForMicro > 0.002f || coupledJawForMicro > 0.002f ||
                                           _speechPoutAccent > 0.002f || _speechBreathYawnAccent > 0.002f;
            if ((effSoftCat > 0.002f || _appliedTactileMicroLastFrame || _appliedMoodMicroLastFrame || _appliedSpeechOrCoupledMicroLastFrame) && !_microExpressionWeights.ContainsKey("softCatSmile"))
            {
                ApplyCustomExpressionWeight("softCatSmile", effSoftCat, vrmInstance, characterMesh, characterMeshes);
            }
            if ((effSleepy > 0.002f || headpatDynamicsWeight > 0.002f || _appliedMoodMicroLastFrame) && !_microExpressionWeights.ContainsKey("sleepyHalfLid"))
            {
                ApplyCustomExpressionWeight("sleepyHalfLid", effSleepy, vrmInstance, characterMesh, characterMeshes);
            }
            if ((effYawn > 0.002f || _appliedSpeechOrCoupledMicroLastFrame) && !_microExpressionWeights.ContainsKey("yawnOpen"))
            {
                ApplyCustomExpressionWeight("yawnOpen", effYawn, vrmInstance, characterMesh, characterMeshes);
            }
            if ((effPout > 0.002f || _appliedTactileMicroLastFrame || _appliedSpeechOrCoupledMicroLastFrame) && !_microExpressionWeights.ContainsKey("curiousPout"))
            {
                ApplyCustomExpressionWeight("curiousPout", effPout, vrmInstance, characterMesh, characterMeshes);
            }
            if ((effBlush > 0.002f || _appliedTactileMicroLastFrame || _appliedMoodMicroLastFrame) && !_microExpressionWeights.ContainsKey("cheekBlush"))
            {
                ApplyCustomExpressionWeight("cheekBlush", effBlush, vrmInstance, characterMesh, characterMeshes);
            }
            _appliedMoodMicroLastFrame = hasMoodMicro;
            _appliedTactileMicroLastFrame = hasTactileMicro;
            _appliedSpeechOrCoupledMicroLastFrame = hasSpeechOrCoupledMicro;

            bool hasEmotionBoost = tactileOverlay.SurprisedBoost > 0.002f || tactileOverlay.HappyBoost > 0.002f || _speechSurprisedAccent > 0.002f;
            if (hasEmotionBoost || _appliedTactileEmotionBoostLastFrame)
            {
                float baseSurprised = _currentEmotionWeights.TryGetValue("surprised", out float sw) ? sw : 0f;
                float baseHappy = _currentEmotionWeights.TryGetValue("happy", out float hw) ? hw : 0f;
                float effSurprised = Mathf.Max(baseSurprised, Mathf.Max(tactileOverlay.SurprisedBoost, _speechSurprisedAccent));
                float effHappy = Mathf.Max(baseHappy, tactileOverlay.HappyBoost);
                ApplyPresetExpressionWeight(EmotionBlendShapeMap["surprised"].preset, EmotionBlendShapeMap["surprised"].shapeNames, effSurprised, vrmInstance, characterMesh, characterMeshes);
                ApplyPresetExpressionWeight(EmotionBlendShapeMap["happy"].preset, EmotionBlendShapeMap["happy"].shapeNames, effHappy, vrmInstance, characterMesh, characterMeshes);
                _appliedTactileEmotionBoostLastFrame = hasEmotionBoost;
            }

            FlushArkit52MicroExpressions(vrmInstance, characterMesh, characterMeshes);
            if (_useSpeechArticulation && _hybridArkitSpeechTouchedShapes.Count > 0)
            {
                FlushHybridArkit52Speech(in _activeSpeechFrame, vrmInstance, characterMesh, characterMeshes);
            }
            if (isSeatedMode || _sitChairDrapeWeight > 0.001f || _leanDeskDrapeWeight > 0.001f)
            {
                ApplyCustomExpressionWeight("Sit_Chair_Drape", _sitChairDrapeWeight, vrmInstance, characterMesh, characterMeshes);
                ApplyCustomExpressionWeight("Lean_Desk_Drape", _leanDeskDrapeWeight, vrmInstance, characterMesh, characterMeshes);
            }
            if (_asmrLookUpWeight > 0.001f)
            {
                ApplyAsmrLookUpExpression(_asmrLookUpWeight, vrmInstance, characterMesh, characterMeshes);
            }
        }

        /// <summary>
        /// Immediately restores base micro-expression and emotion weights if a tactile or cursor-toy
        /// facial overlay was active on the previous frame (e.g., when transitioning directly into Dance).
        /// </summary>
        public void ClearTactileOverlayIfActive(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (!_appliedTactileMicroLastFrame && !_appliedTactileEmotionBoostLastFrame) return;

            if (_appliedTactileMicroLastFrame)
            {
                float baseSoftCat = _microExpressionWeights.TryGetValue("softCatSmile", out float sc) ? sc : 0f;
                float basePout = _microExpressionWeights.TryGetValue("curiousPout", out float cp) ? cp : 0f;
                float baseBlush = _microExpressionWeights.TryGetValue("cheekBlush", out float cb) ? cb : 0f;
                _effectiveMicroExpressionWeights["softCatSmile"] = baseSoftCat;
                _effectiveMicroExpressionWeights["curiousPout"] = basePout;
                _effectiveMicroExpressionWeights["cheekBlush"] = baseBlush;
                ApplyCustomExpressionWeight("softCatSmile", baseSoftCat, vrmInstance, characterMesh, characterMeshes);
                ApplyCustomExpressionWeight("curiousPout", basePout, vrmInstance, characterMesh, characterMeshes);
                ApplyCustomExpressionWeight("cheekBlush", baseBlush, vrmInstance, characterMesh, characterMeshes);
                FlushArkit52MicroExpressions(vrmInstance, characterMesh, characterMeshes);
                _appliedTactileMicroLastFrame = false;
            }

            if (_appliedTactileEmotionBoostLastFrame)
            {
                float baseSurprised = _currentEmotionWeights.TryGetValue("surprised", out float sw) ? sw : 0f;
                float baseHappy = _currentEmotionWeights.TryGetValue("happy", out float hw) ? hw : 0f;
                ApplyPresetExpressionWeight(EmotionBlendShapeMap["surprised"].preset, EmotionBlendShapeMap["surprised"].shapeNames, baseSurprised, vrmInstance, characterMesh, characterMeshes);
                ApplyPresetExpressionWeight(EmotionBlendShapeMap["happy"].preset, EmotionBlendShapeMap["happy"].shapeNames, baseHappy, vrmInstance, characterMesh, characterMeshes);
                _appliedTactileEmotionBoostLastFrame = false;
            }
        }

        /// <summary>
        /// Applies an additive Rhythm Cheer wink and cheerful blush/smile overlay cleanly on top of
        /// either Dance or Singing mode WITHOUT zeroing active lip-sync visemes or eye gaze weights.
        /// </summary>
        public void ApplyRhythmCheerFacialOverlay(
            float winkLeftWeight,
            float happyWeight,
            float cheekBlushWeight,
            float softCatSmileWeight,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            float wink = Mathf.Clamp01(winkLeftWeight);
            float happy = Mathf.Clamp01(happyWeight);
            float blush = Mathf.Clamp01(cheekBlushWeight);
            float smile = Mathf.Clamp01(softCatSmileWeight);

            if (wink <= 0.01f && happy <= 0.01f && blush <= 0.01f && smile <= 0.01f)
            {
                ClearRhythmCheerWinkIfActive(vrmInstance, characterMesh, characterMeshes);
                return;
            }

            // Cap happy slightly during an active wink so Miyuki's non-winking right eye stays visibly open and sparkling.
            float baseHappy = _currentEmotionWeights.TryGetValue("happy", out float hw) ? hw : 0f;
            float effHappy = wink > 0.05f ? Mathf.Min(Mathf.Max(baseHappy * 0.55f, happy), 0.52f) : Mathf.Max(baseHappy, happy);
            ApplyPresetExpressionWeight(EmotionBlendShapeMap["happy"].preset, EmotionBlendShapeMap["happy"].shapeNames, effHappy, vrmInstance, characterMesh, characterMeshes);
            _appliedTactileEmotionBoostLastFrame = true;

            if (wink > 0.01f)
            {
                _currentBlinkWeight = 0f;
                _currentBlinkLeftExtra = wink;
                _currentBlinkRightExtra = 0f;
                ApplyPresetExpressionWeight(ExpressionPreset.blink, BlinkFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
                ApplyPresetExpressionWeight(ExpressionPreset.blinkLeft, BlinkLeftFallbackShapeNames, wink, vrmInstance, characterMesh, characterMeshes);
                ApplyPresetExpressionWeight(ExpressionPreset.blinkRight, BlinkRightFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
                _appliedRhythmWinkLastFrame = true;
            }
            else if (_appliedRhythmWinkLastFrame)
            {
                _currentBlinkLeftExtra = 0f;
                ApplyPresetExpressionWeight(ExpressionPreset.blinkLeft, BlinkLeftFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
                _appliedRhythmWinkLastFrame = false;
            }

            float prevBlush = _effectiveMicroExpressionWeights.TryGetValue("cheekBlush", out float pb) ? pb : 0f;
            float prevSmile = _effectiveMicroExpressionWeights.TryGetValue("softCatSmile", out float ps) ? ps : 0f;
            float effBlush = Mathf.Max(prevBlush, blush);
            float effSmile = Mathf.Max(prevSmile, smile);
            _effectiveMicroExpressionWeights["cheekBlush"] = effBlush;
            _effectiveMicroExpressionWeights["softCatSmile"] = effSmile;
            ApplyCustomExpressionWeight("cheekBlush", effBlush, vrmInstance, characterMesh, characterMeshes);
            ApplyCustomExpressionWeight("softCatSmile", effSmile, vrmInstance, characterMesh, characterMeshes);
            _appliedTactileMicroLastFrame = true;

            FlushArkit52MicroExpressions(vrmInstance, characterMesh, characterMeshes);
        }

        public void ClearRhythmCheerWinkIfActive(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (!_appliedRhythmWinkLastFrame) return;
            _currentBlinkLeftExtra = 0f;
            ApplyPresetExpressionWeight(ExpressionPreset.blinkLeft, BlinkLeftFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
            FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);
            _appliedRhythmWinkLastFrame = false;
        }

        public void ApplyDanceVrmaLookAt(
            LookAtInput? lookAt,
            Vrm10Instance vrmInstance,
            MiyukiAvatarPoseCompositor poseCompositor)
        {
            if (lookAt.HasValue)
            {
                if (IsVrmRuntimeReady(vrmInstance) && vrmInstance.Runtime.LookAt != null)
                {
                    if (!_hasSavedLookAtTargetType)
                    {
                        _savedLookAtTargetType = vrmInstance.LookAtTargetType;
                        _hasSavedLookAtTargetType = true;
                    }
                    vrmInstance.LookAtTargetType = VRM10ObjectLookAt.LookAtTargetTypes.YawPitchValue;
                    if (lookAt.Value.YawPitch is LookAtEyeDirection dir)
                    {
                        vrmInstance.Runtime.LookAt.SetYawPitchManually(dir.Yaw, dir.Pitch);
                    }
                    else if (lookAt.Value.WorldPosition is Vector3 worldPos)
                    {
                        var (yaw, pitch) = vrmInstance.Runtime.LookAt.CalculateYawPitchFromLookAtPosition(worldPos);
                        vrmInstance.Runtime.LookAt.SetYawPitchManually(yaw, pitch);
                    }
                }
                else if (lookAt.Value.YawPitch is LookAtEyeDirection editDir && poseCompositor != null)
                {
                    if (poseCompositor.LeftEyeBone != null) poseCompositor.ApplyWorldAlignedDeltaRotation(poseCompositor.LeftEyeBone, -editDir.Pitch, editDir.Yaw);
                    if (poseCompositor.RightEyeBone != null) poseCompositor.ApplyWorldAlignedDeltaRotation(poseCompositor.RightEyeBone, -editDir.Pitch, editDir.Yaw);
                }
                return;
            }

            if (_hasSavedLookAtTargetType && vrmInstance != null)
            {
                vrmInstance.LookAtTargetType = _savedLookAtTargetType;
                _hasSavedLookAtTargetType = false;
            }
        }

        public void ApplyDanceFacialWeights(
            Dictionary<string, float> weights,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            foreach (var kvp in EmotionBlendShapeMap)
            {
                float w = GetClampedWeight(weights, kvp.Key);
                _currentEmotionWeights[kvp.Key] = w;
                ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, w, vrmInstance, characterMesh, characterMeshes);
            }

            float blink = GetClampedWeight(weights, "blink");
            float winkExtraL = Mathf.Max(0f, GetClampedWeight(weights, "blinkLeft") - blink);
            float winkExtraR = Mathf.Max(0f, GetClampedWeight(weights, "blinkRight") - blink);
            _currentBlinkWeight = blink;
            _currentBlinkLeftExtra = GetClampedWeight(weights, "blinkLeft");
            _currentBlinkRightExtra = GetClampedWeight(weights, "blinkRight");
            ApplyPresetExpressionWeight(ExpressionPreset.blink, BlinkFallbackShapeNames, blink, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.blinkLeft, BlinkLeftFallbackShapeNames, winkExtraL, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.blinkRight, BlinkRightFallbackShapeNames, winkExtraR, vrmInstance, characterMesh, characterMeshes);

            foreach (var kvp in VisemeBlendShapeMap)
            {
                float w = GetClampedWeight(weights, kvp.Key);
                _currentVisemeWeights[kvp.Key] = w;
                ApplyPresetExpressionWeight(kvp.Value.preset, kvp.Value.shapeNames, w, vrmInstance, characterMesh, characterMeshes);
            }

            _asmrLookUpWeight = GetClampedWeight(weights, "lookUp");
            _currentLookDownWeight = GetClampedWeight(weights, "lookDown");
            _currentLookLeftWeight = GetClampedWeight(weights, "lookLeft");
            _currentLookRightWeight = GetClampedWeight(weights, "lookRight");
            ApplyPresetExpressionWeight(ExpressionPreset.lookUp, LookUpFallbackShapeNames, _asmrLookUpWeight, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.lookDown, LookDownFallbackShapeNames, _currentLookDownWeight, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.lookLeft, LookLeftFallbackShapeNames, _currentLookLeftWeight, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.lookRight, LookRightFallbackShapeNames, _currentLookRightWeight, vrmInstance, characterMesh, characterMeshes);

            float danceSoftCat = GetClampedWeight(weights, "softCatSmile");
            float danceSleepy = GetClampedWeight(weights, "sleepyHalfLid");
            float dancePout = GetClampedWeight(weights, "curiousPout");
            float danceYawn = GetClampedWeight(weights, "yawnOpen");
            _effectiveMicroExpressionWeights["softCatSmile"] = danceSoftCat;
            _effectiveMicroExpressionWeights["sleepyHalfLid"] = danceSleepy;
            _effectiveMicroExpressionWeights["curiousPout"] = dancePout;
            _effectiveMicroExpressionWeights["yawnOpen"] = danceYawn;

            FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);

            ApplyCustomExpressionWeight("cheekBlush", GetClampedWeight(weights, "cheekBlush"), vrmInstance, characterMesh, characterMeshes);
            ApplyCustomExpressionWeight("softCatSmile", danceSoftCat, vrmInstance, characterMesh, characterMeshes);
            ApplyCustomExpressionWeight("sleepyHalfLid", danceSleepy, vrmInstance, characterMesh, characterMeshes);
            ApplyCustomExpressionWeight("curiousPout", dancePout, vrmInstance, characterMesh, characterMeshes);
            ApplyCustomExpressionWeight("yawnOpen", danceYawn, vrmInstance, characterMesh, characterMeshes);
            if (!_hasArkit52Fallback)
            {
                FlushArkit52MicroExpressions(vrmInstance, characterMesh, characterMeshes);
            }
            ApplyCustomExpressionWeight("Sit_Chair_Drape", 0f, vrmInstance, characterMesh, characterMeshes);
            ApplyCustomExpressionWeight("Lean_Desk_Drape", 0f, vrmInstance, characterMesh, characterMeshes);

            for (int i = 0; i < _activeExtraDanceCustomExprs.Count; i++)
            {
                string prevKey = _activeExtraDanceCustomExprs[i];
                if (weights == null || !weights.ContainsKey(prevKey))
                {
                    ApplyCustomExpressionWeight(prevKey, 0f, vrmInstance, characterMesh, characterMeshes);
                }
            }
            _activeExtraDanceCustomExprs.Clear();

            if (weights != null)
            {
                foreach (var kvp in weights)
                {
                    if (string.IsNullOrEmpty(kvp.Key) || KnownDanceFacialKeys.Contains(kvp.Key)) continue;
                    ApplyCustomExpressionWeight(kvp.Key, Mathf.Clamp01(kvp.Value), vrmInstance, characterMesh, characterMeshes);
                    _activeExtraDanceCustomExprs.Add(kvp.Key);
                }
            }
        }

        public void ClearDanceFacialOverrides(
            string currentEmotion,
            bool isSpeaking,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes,
            MiyukiAvatarPoseCompositor poseCompositor)
        {
            _currentBlinkLeftExtra = 0f;
            _currentBlinkRightExtra = 0f;
            _asmrLookUpWeight = 0f;
            _currentLookDownWeight = 0f;
            _currentLookLeftWeight = 0f;
            _currentLookRightWeight = 0f;
            ApplyPresetExpressionWeight(ExpressionPreset.blinkLeft, BlinkLeftFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.blinkRight, BlinkRightFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.blink, BlinkFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.lookUp, LookUpFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.lookDown, LookDownFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.lookLeft, LookLeftFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
            ApplyPresetExpressionWeight(ExpressionPreset.lookRight, LookRightFallbackShapeNames, 0f, vrmInstance, characterMesh, characterMeshes);
            for (int i = 0; i < _activeExtraDanceCustomExprs.Count; i++)
            {
                ApplyCustomExpressionWeight(_activeExtraDanceCustomExprs[i], 0f, vrmInstance, characterMesh, characterMeshes);
            }
            _activeExtraDanceCustomExprs.Clear();
            for (int i = 0; i < Arkit52BlendShapeRemapper.RemappableMicroExpressionNames.Length; i++)
            {
                string microKey = Arkit52BlendShapeRemapper.RemappableMicroExpressionNames[i];
                _effectiveMicroExpressionWeights[microKey] = _microExpressionWeights.TryGetValue(microKey, out float saved) ? saved : 0f;
            }
            _facialArbiter.Reset();
            ClearLiveArkit52IfActive(vrmInstance, characterMesh, characterMeshes);
            ClearHybridArkitSpeechIfTouched(vrmInstance, characterMesh, characterMeshes);
            ApplyDanceVrmaLookAt(null, vrmInstance, poseCompositor);
            SetViseme(null, 0f, currentEmotion, isSpeaking, vrmInstance, characterMesh, characterMeshes);
            ApplyAllEmotionWeightsImmediate(NormalizeEmotionName(currentEmotion), vrmInstance, characterMesh, characterMeshes);
            if (!_hasArkit52Fallback)
            {
                FlushArkit52MicroExpressions(vrmInstance, characterMesh, characterMeshes);
            }
        }

        private static float GetClampedWeight(Dictionary<string, float> weights, string key)
        {
            return (weights != null && weights.TryGetValue(key, out float v)) ? Mathf.Clamp01(v) : 0f;
        }

        private static ExpressionKey GetPresetExpressionKey(ExpressionPreset preset)
        {
            if (PresetExpressionKeyCache.TryGetValue(preset, out ExpressionKey cached))
            {
                return cached;
            }
            ExpressionKey created = ExpressionKey.CreateFromPreset(preset);
            PresetExpressionKeyCache[preset] = created;
            return created;
        }

        private ExpressionKey GetOrCreateCustomExpressionKey(string exprName)
        {
            if (!_customExpressionKeyCache.TryGetValue(exprName, out ExpressionKey key))
            {
                key = ExpressionKey.CreateCustom(exprName);
                _customExpressionKeyCache[exprName] = key;
            }
            return key;
        }

        private void ApplyPresetExpressionWeight(
            ExpressionPreset preset,
            string[] fallbackShapeNames,
            float weight01,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            EnsureVrmExpressionCache(vrmInstance);
            ExpressionKey key = GetPresetExpressionKey(preset);
            if (IsVrmRuntimeReady(vrmInstance) && _vrmRuntimeExpressionKeys.Contains(key))
            {
                vrmInstance.Runtime.Expression.SetWeight(key, weight01);
                return;
            }

            if (fallbackShapeNames != null)
            {
                float pct = weight01 * 100f;
                for (int i = 0; i < fallbackShapeNames.Length; i++)
                {
                    ApplyBlendShapeWeightToAllMeshes(fallbackShapeNames[i], pct, characterMesh, characterMeshes);
                }
            }
        }

        private void ApplyCustomExpressionWeight(
            string exprName,
            float weight01,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (string.IsNullOrEmpty(exprName)) return;
            EnsureVrmExpressionCache(vrmInstance);
            ExpressionKey key = GetOrCreateCustomExpressionKey(exprName);
            if (IsVrmRuntimeReady(vrmInstance) && _vrmRuntimeExpressionKeys.Contains(key))
            {
                vrmInstance.Runtime.Expression.SetWeight(key, weight01);
                return;
            }

            if (_customMorphBindingCache.TryGetValue(exprName, out CachedMorphBinding[] cachedBindings))
            {
                for (int i = 0; i < cachedBindings.Length; i++)
                {
                    CachedMorphBinding b = cachedBindings[i];
                    if (b.smr != null)
                    {
                        b.smr.SetBlendShapeWeight(b.index, Mathf.Clamp(weight01 * b.weight * 100f, 0f, 100f));
                    }
                }
                return;
            }

            ApplyBlendShapeWeightToAllMeshes(exprName, weight01 * 100f, characterMesh, characterMeshes);
        }

        private void ApplyBlendShapeWeightToAllMeshes(
            string shapeName,
            float weight,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (characterMeshes != null)
            {
                for (int i = 0; i < characterMeshes.Length; i++)
                {
                    ApplyBlendShapeWeight(characterMeshes[i], shapeName, weight);
                }
            }
            if (characterMesh != null)
            {
                ApplyBlendShapeWeight(characterMesh, shapeName, weight);
            }
        }

        private void ApplyBlendShapeWeight(SkinnedMeshRenderer smr, string shapeName, float weight)
        {
            if (smr == null || smr.sharedMesh == null || string.IsNullOrEmpty(shapeName)) return;
            if (!_meshBlendShapeIndexCache.TryGetValue(smr, out Dictionary<string, int> indexMap))
            {
                indexMap = new Dictionary<string, int>(16, StringComparer.Ordinal);
                _meshBlendShapeIndexCache[smr] = indexMap;
            }
            if (!indexMap.TryGetValue(shapeName, out int idx))
            {
                idx = smr.sharedMesh.GetBlendShapeIndex(shapeName);
                indexMap[shapeName] = idx;
            }
            if (idx >= 0)
            {
                smr.SetBlendShapeWeight(idx, weight);
            }
        }

        private void EnsureArkit52FallbackDetection(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            EnsureVrmExpressionCache(vrmInstance);
            int meshArrLen = characterMeshes != null ? characterMeshes.Length : 0;
            bool vrmRuntimeReady = IsVrmRuntimeReady(vrmInstance);
            if (_arkitDetectionEvaluated &&
                _lastArkitPrimaryMesh == characterMesh &&
                _lastArkitMeshArrayLen == meshArrLen &&
                _lastArkitVrmInstance == vrmInstance &&
                _lastArkitVrmRuntimeReady == vrmRuntimeReady)
            {
                return;
            }

            _arkitDetectionEvaluated = true;
            _lastArkitPrimaryMesh = characterMesh;
            _lastArkitMeshArrayLen = meshArrLen;
            _lastArkitVrmInstance = vrmInstance;
            _lastArkitVrmRuntimeReady = vrmRuntimeReady;
            _nativeCustomExprPresenceCache.Clear();

            bool hasVrm1Preset = vrmRuntimeReady && (
                _vrmRuntimeExpressionKeys.Contains(GetPresetExpressionKey(ExpressionPreset.happy)) ||
                _vrmRuntimeExpressionKeys.Contains(GetPresetExpressionKey(ExpressionPreset.aa)) ||
                _vrmRuntimeExpressionKeys.Contains(PresetBlinkKey));

            bool hasNativeShape = HasAnyShapeName(characterMesh, characterMeshes,
                "Face.M_F00_000_00_Fcl_ALL_Joy",
                "Face.M_F00_000_00_Fcl_MTH_A",
                "Face.M_F00_000_00_Fcl_EYE_Close",
                "happy",
                "aa",
                "blink");

            _detectedArkit52Count = Arkit52BlendShapeRemapper.DetectArkit52Count(characterMesh, characterMeshes);
            _hasArkit52Fallback = !hasVrm1Preset && !hasNativeShape && _detectedArkit52Count > 0;
        }

        private static bool HasAnyShapeName(
            SkinnedMeshRenderer primary,
            SkinnedMeshRenderer[] meshes,
            params string[] candidateNames)
        {
            bool CheckRenderer(SkinnedMeshRenderer smr)
            {
                if (smr == null || smr.sharedMesh == null) return false;
                Mesh mesh = smr.sharedMesh;
                for (int i = 0; i < candidateNames.Length; i++)
                {
                    if (mesh.GetBlendShapeIndex(candidateNames[i]) >= 0) return true;
                }
                return false;
            }

            if (CheckRenderer(primary)) return true;
            if (meshes != null)
            {
                for (int i = 0; i < meshes.Length; i++)
                {
                    if (CheckRenderer(meshes[i])) return true;
                }
            }
            return false;
        }

        private bool HasNativeOrVrmCustomExpression(
            string exprName,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (string.IsNullOrEmpty(exprName)) return false;
            if (_nativeCustomExprPresenceCache.TryGetValue(exprName, out bool cached))
            {
                return cached;
            }

            bool hasVrmCustom = IsVrmRuntimeReady(vrmInstance) &&
                                _vrmRuntimeExpressionKeys.Contains(GetOrCreateCustomExpressionKey(exprName));
            bool hasCustomBinding = _customMorphBindingCache.ContainsKey(exprName);
            bool hasMeshShape = HasAnyShapeName(characterMesh, characterMeshes, exprName);
            bool present = hasVrmCustom || hasCustomBinding || hasMeshShape;
            _nativeCustomExprPresenceCache[exprName] = present;
            return present;
        }

        private bool PopulateArkitMicroInput(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            _arkitMicroInputScratch.Clear();
            bool anyActive = false;
            for (int i = 0; i < Arkit52BlendShapeRemapper.RemappableMicroExpressionNames.Length; i++)
            {
                string key = Arkit52BlendShapeRemapper.RemappableMicroExpressionNames[i];
                if (HasNativeOrVrmCustomExpression(key, vrmInstance, characterMesh, characterMeshes))
                {
                    continue;
                }
                if (_effectiveMicroExpressionWeights.TryGetValue(key, out float val) && val > 0.0001f)
                {
                    float clamped = Mathf.Clamp01(val);
                    _arkitMicroInputScratch[key] = clamped;
                    anyActive = true;
                }
            }
            return anyActive;
        }

        private void ApplyArkitWeightMapToMeshes(
            Dictionary<string, float> weightMap,
            bool onlyActiveOrTouched,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            void ApplyToMesh(SkinnedMeshRenderer smr)
            {
                if (smr == null || smr.sharedMesh == null) return;
                if (!_meshArkitIndexCache.TryGetValue(smr, out Dictionary<string, int> arkitMap))
                {
                    arkitMap = Arkit52BlendShapeRemapper.BuildMeshArkitIndexMap(smr);
                    _meshArkitIndexCache[smr] = arkitMap;
                }
                if (arkitMap.Count == 0) return;

                if (!onlyActiveOrTouched)
                {
                    foreach (var kvp in arkitMap)
                    {
                        float w01 = weightMap.TryGetValue(kvp.Key, out float val) ? val : 0f;
                        smr.SetBlendShapeWeight(kvp.Value, Mathf.Clamp(w01 * 100f, 0f, 100f));
                    }
                    return;
                }

                for (int i = 0; i < Arkit52BlendShapeRemapper.MicroExpressionArkit52ShapeNames.Length; i++)
                {
                    string shape = Arkit52BlendShapeRemapper.MicroExpressionArkit52ShapeNames[i];
                    if (!arkitMap.TryGetValue(shape, out int idx)) continue;
                    float w01 = weightMap.TryGetValue(shape, out float val) ? val : 0f;
                    if (w01 > 0.0001f)
                    {
                        smr.SetBlendShapeWeight(idx, Mathf.Clamp(w01 * 100f, 0f, 100f));
                    }
                    else if (_hybridArkitMicroTouchedShapes.Contains(shape))
                    {
                        smr.SetBlendShapeWeight(idx, 0f);
                    }
                }
            }

            if (characterMeshes != null)
            {
                for (int i = 0; i < characterMeshes.Length; i++)
                {
                    ApplyToMesh(characterMeshes[i]);
                }
            }
            if (characterMesh != null)
            {
                bool alreadyApplied = false;
                if (characterMeshes != null)
                {
                    for (int i = 0; i < characterMeshes.Length; i++)
                    {
                        if (characterMeshes[i] == characterMesh)
                        {
                            alreadyApplied = true;
                            break;
                        }
                    }
                }
                if (!alreadyApplied) ApplyToMesh(characterMesh);
            }
        }

        private void FlushArkit52MicroExpressions(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            EnsureArkit52FallbackDetection(vrmInstance, characterMesh, characterMeshes);
            if (_detectedArkit52Count <= 0) return;

            if (_hasArkit52Fallback)
            {
                FlushArkit52FallbackIfActive(vrmInstance, characterMesh, characterMeshes);
                return;
            }

            // Hybrid VRM1/native + ARKit52 avatar: drive only ARKit shapes mapped from absent custom micro-expressions
            bool anyActive = PopulateArkitMicroInput(vrmInstance, characterMesh, characterMeshes);
            if (!anyActive && _hybridArkitMicroTouchedShapes.Count == 0) return;

            Arkit52BlendShapeRemapper.EvaluateMicroExpressionArkit52Weights(_arkitMicroInputScratch, _arkitMicroWeightsBuffer);
            ApplyArkitWeightMapToMeshes(_arkitMicroWeightsBuffer, onlyActiveOrTouched: true, characterMesh, characterMeshes);

            for (int i = 0; i < Arkit52BlendShapeRemapper.MicroExpressionArkit52ShapeNames.Length; i++)
            {
                string shape = Arkit52BlendShapeRemapper.MicroExpressionArkit52ShapeNames[i];
                float w01 = _arkitMicroWeightsBuffer.TryGetValue(shape, out float val) ? val : 0f;
                if (w01 > 0.0001f)
                {
                    _hybridArkitMicroTouchedShapes.Add(shape);
                }
                else
                {
                    _hybridArkitMicroTouchedShapes.Remove(shape);
                }
            }
        }

        private bool HasAnyArkitSpeechMouthShape(SkinnedMeshRenderer characterMesh, SkinnedMeshRenderer[] characterMeshes)
        {
            bool CheckRenderer(SkinnedMeshRenderer smr)
            {
                if (smr == null || smr.sharedMesh == null) return false;
                if (!_meshArkitIndexCache.TryGetValue(smr, out Dictionary<string, int> arkitMap))
                {
                    arkitMap = Arkit52BlendShapeRemapper.BuildMeshArkitIndexMap(smr);
                    _meshArkitIndexCache[smr] = arkitMap;
                }
                return arkitMap.ContainsKey("jawOpen") || arkitMap.ContainsKey("mouthClose") ||
                       arkitMap.ContainsKey("mouthFunnel") || arkitMap.ContainsKey("mouthPucker");
            }

            if (CheckRenderer(characterMesh)) return true;
            if (characterMeshes != null)
            {
                for (int i = 0; i < characterMeshes.Length; i++)
                {
                    if (CheckRenderer(characterMeshes[i])) return true;
                }
            }
            return false;
        }

        private void FlushHybridArkit52Speech(
            in SpeechArticulationFrame frame,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            Arkit52BlendShapeRemapper.EvaluateSpeechCoarticulationArkit52Weights(in frame, _arkitSpeechWeightsBuffer);
            ApplyArkitSpeechWeightMapToMeshes(_arkitSpeechWeightsBuffer, vrmInstance, characterMesh, characterMeshes);

            for (int i = 0; i < Arkit52BlendShapeRemapper.SpeechArkit52ShapeNames.Length; i++)
            {
                string shape = Arkit52BlendShapeRemapper.SpeechArkit52ShapeNames[i];
                float w01 = _arkitSpeechWeightsBuffer.TryGetValue(shape, out float val) ? val : 0f;
                if (w01 > 0.0001f) _hybridArkitSpeechTouchedShapes.Add(shape);
                else _hybridArkitSpeechTouchedShapes.Remove(shape);
            }
        }

        /// <summary>
        /// Re-applies active Tier 2 Hybrid ARKit-52 raw mesh blendshape weights (both U8 speech and U5 live
        /// webcam ARKit-52) after UniVRM10's MorphTargetBindingMerger (LateUpdate order 11000) so VRM10
        /// never zeroes raw ARKit shapes.
        /// </summary>
        public void ReapplyHybridArkitSpeechPostVrmIfActive(
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (_hasActiveLiveArkit52)
            {
                ApplyArkitWeightMapToMeshes(_liveArkit52WeightsBuffer, onlyActiveOrTouched: false, characterMesh, characterMeshes);
                return;
            }
            if (_hasArkit52Fallback || _hybridArkitSpeechTouchedShapes.Count == 0) return;
            ApplyArkitSpeechWeightMapToMeshes(_arkitSpeechWeightsBuffer, vrmInstance: null, characterMesh, characterMeshes);
        }

        private void ApplyFullArkit52MapToMeshesAndVrm(
            Dictionary<string, float> weightMap,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (IsVrmRuntimeReady(vrmInstance))
            {
                EnsureVrmExpressionCache(vrmInstance);
                for (int i = 0; i < Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames.Length; i++)
                {
                    string shape = Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames[i];
                    ExpressionKey customKey = GetOrCreateCustomExpressionKey(shape);
                    if (_vrmRuntimeExpressionKeys.Contains(customKey))
                    {
                        float w01 = weightMap.TryGetValue(shape, out float val) ? Mathf.Clamp01(val) : 0f;
                        vrmInstance.Runtime.Expression.SetWeight(customKey, w01);
                    }
                }
            }
            ApplyArkitWeightMapToMeshes(weightMap, onlyActiveOrTouched: false, characterMesh, characterMeshes);
        }

        private void ClearLiveArkit52IfActive(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (!_hasActiveLiveArkit52) return;
            _hasActiveLiveArkit52 = false;
            for (int i = 0; i < Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames.Length; i++)
            {
                _liveArkit52WeightsBuffer[Arkit52BlendShapeRemapper.CanonicalArkit52ShapeNames[i]] = 0f;
            }
            ApplyFullArkit52MapToMeshesAndVrm(_liveArkit52WeightsBuffer, vrmInstance, characterMesh, characterMeshes);
        }

        private void ClearHybridArkitSpeechIfTouched(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            if (_hybridArkitSpeechTouchedShapes.Count == 0) return;
            for (int i = 0; i < Arkit52BlendShapeRemapper.SpeechArkit52ShapeNames.Length; i++)
            {
                _arkitSpeechWeightsBuffer[Arkit52BlendShapeRemapper.SpeechArkit52ShapeNames[i]] = 0f;
            }
            ApplyArkitSpeechWeightMapToMeshes(_arkitSpeechWeightsBuffer, vrmInstance, characterMesh, characterMeshes);
            _hybridArkitSpeechTouchedShapes.Clear();
        }

        private void ApplyArkitSpeechWeightMapToMeshes(
            Dictionary<string, float> weightMap,
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes)
        {
            // Write via Vrm10RuntimeExpression when a PerfectSync avatar registers ARKit-52 shapes as VRM10 custom clips
            if (IsVrmRuntimeReady(vrmInstance))
            {
                EnsureVrmExpressionCache(vrmInstance);
                for (int i = 0; i < Arkit52BlendShapeRemapper.SpeechArkit52ShapeNames.Length; i++)
                {
                    string shape = Arkit52BlendShapeRemapper.SpeechArkit52ShapeNames[i];
                    ExpressionKey customKey = GetOrCreateCustomExpressionKey(shape);
                    if (!_vrmRuntimeExpressionKeys.Contains(customKey)) continue;
                    float w01 = weightMap.TryGetValue(shape, out float val) ? val : 0f;
                    if (_hybridArkitMicroTouchedShapes.Contains(shape) && _arkitMicroWeightsBuffer.TryGetValue(shape, out float microW))
                    {
                        w01 = Mathf.Max(w01, microW);
                    }
                    if (w01 > 0.0001f || _hybridArkitSpeechTouchedShapes.Contains(shape))
                    {
                        vrmInstance.Runtime.Expression.SetWeight(customKey, Mathf.Clamp01(w01));
                    }
                }
            }

            void ApplyToMesh(SkinnedMeshRenderer smr)
            {
                if (smr == null || smr.sharedMesh == null) return;
                if (!_meshArkitIndexCache.TryGetValue(smr, out Dictionary<string, int> arkitMap))
                {
                    arkitMap = Arkit52BlendShapeRemapper.BuildMeshArkitIndexMap(smr);
                    _meshArkitIndexCache[smr] = arkitMap;
                }
                if (arkitMap.Count == 0) return;

                for (int i = 0; i < Arkit52BlendShapeRemapper.SpeechArkit52ShapeNames.Length; i++)
                {
                    string shape = Arkit52BlendShapeRemapper.SpeechArkit52ShapeNames[i];
                    if (!arkitMap.TryGetValue(shape, out int idx)) continue;
                    float w01 = weightMap.TryGetValue(shape, out float val) ? val : 0f;
                    if (_hybridArkitMicroTouchedShapes.Contains(shape) && _arkitMicroWeightsBuffer.TryGetValue(shape, out float microW))
                    {
                        w01 = Mathf.Max(w01, microW);
                    }
                    if (w01 > 0.0001f)
                    {
                        smr.SetBlendShapeWeight(idx, Mathf.Clamp(w01 * 100f, 0f, 100f));
                    }
                    else if (_hybridArkitSpeechTouchedShapes.Contains(shape))
                    {
                        smr.SetBlendShapeWeight(idx, 0f);
                    }
                }
            }

            if (characterMeshes != null)
            {
                for (int i = 0; i < characterMeshes.Length; i++) ApplyToMesh(characterMeshes[i]);
            }
            if (characterMesh != null)
            {
                bool dup = false;
                if (characterMeshes != null)
                {
                    for (int i = 0; i < characterMeshes.Length; i++)
                    {
                        if (characterMeshes[i] == characterMesh) { dup = true; break; }
                    }
                }
                if (!dup) ApplyToMesh(characterMesh);
            }
        }

        private void FlushArkit52FallbackIfActive(
            Vrm10Instance vrmInstance,
            SkinnedMeshRenderer characterMesh,
            SkinnedMeshRenderer[] characterMeshes,
            float? effectiveBlinkOverride = null)
        {
            EnsureArkit52FallbackDetection(vrmInstance, characterMesh, characterMeshes);
            if (!_hasArkit52Fallback) return;

            float effBlink = effectiveBlinkOverride.HasValue
                ? Mathf.Clamp01(effectiveBlinkOverride.Value)
                : _currentBlinkWeight;

            PopulateArkitMicroInput(vrmInstance, characterMesh, characterMeshes);

            float speechBlend = _livePoseDirectSpeechBlend >= 0f ? _livePoseDirectSpeechBlend : 1f;
            bool useDirectSpeech = speechBlend > 0.001f && (_useSpeechArticulation || !_activeSpeechFrame.IsNearZero());
            Arkit52BlendShapeRemapper.EvaluateCompositeArkit52Weights(
                _currentEmotionWeights,
                _currentVisemeWeights,
                effBlink,
                _currentBlinkLeftExtra,
                _currentBlinkRightExtra,
                _asmrLookUpWeight,
                _currentLookDownWeight,
                _currentLookLeftWeight,
                _currentLookRightWeight,
                _arkitMicroInputScratch,
                hasDirectSpeechArticulation: useDirectSpeech,
                speechArticulation: in _activeSpeechFrame,
                _arkitWeightsBuffer,
                directSpeechBlend01: speechBlend);

            ApplyArkitWeightMapToMeshes(_arkitWeightsBuffer, onlyActiveOrTouched: false, characterMesh, characterMeshes);
        }
    }
}
