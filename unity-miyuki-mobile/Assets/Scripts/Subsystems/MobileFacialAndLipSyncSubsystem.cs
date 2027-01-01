using System;
using JoyfulPascal.Miyuki.Core;
using UniVRM10;
using UnityEngine;
using UnityEngine.Scripting;

namespace JoyfulPascal.Mobile
{
    /// <summary>
    /// Owns facial expressions, ARKit-52 speech articulation damping, procedural blinking,
    /// viseme lip-sync, head SDF shader globals, face micro-detail weights, and procedural
    /// breathing / head-look / gesture motion for MiyukiMobileBootstrap.
    /// </summary>
    internal sealed class MobileFacialAndLipSyncSubsystem
    {
        private static readonly int HeadForwardWsId = Shader.PropertyToID("_HeadForwardWS");
        private static readonly int HeadRightWsId = Shader.PropertyToID("_HeadRightWS");
        private static readonly int HeadUpWsId = Shader.PropertyToID("_HeadUpWS");

        private static readonly ExpressionPreset[] EmotionPresets =
        {
            ExpressionPreset.happy,
            ExpressionPreset.angry,
            ExpressionPreset.sad,
            ExpressionPreset.relaxed,
            ExpressionPreset.surprised,
            ExpressionPreset.neutral
        };

        private static readonly ExpressionPreset[] VisemePresets =
        {
            ExpressionPreset.aa,
            ExpressionPreset.ih,
            ExpressionPreset.ou,
            ExpressionPreset.ee,
            ExpressionPreset.oh
        };

        [Serializable]
        [Preserve]
        private struct MobileSpeechArticulationPayload
        {
            public float jo, mc, mf, mp, mrl, mru, mpr, mst, msm, mld, muu, msu, to;
            public float biu, bou, cs, br, ss, rms;
            public float aa, ih, ou, ee, oh;
        }

        private readonly MiyukiMobileBootstrap _host;
        private readonly SpeechArticulationDamper _speechDamper = new SpeechArticulationDamper();

        private string _emotion = "neutral";
        private string _activeViseme;
        private float _visemeWeight;
        private float _speechArticulationExpiry;
        private bool _hasSpeechArticulation;
        private SpeechArticulationFrame _lastScaledSpeechFrame;

        private bool _isSpeaking;
        private bool _isListening;
        private bool _isThinking;
        private string _gesture = "Idle";
        private float _gestureRemaining;
        private Vector2 _lookAtNorm = Vector2.zero;
        private bool _lookAtActive;
        private float _livelinessScale = 1.0f;

        private float _blinkTimer = 2.8f;
        private float _blinkPhase;
        private bool _isBlinking;
        private Vector4 _smoothedMicroDetailWeights;

        public MobileFacialAndLipSyncSubsystem(MiyukiMobileBootstrap host)
        {
            _host = host;
        }

        internal string Emotion => _emotion;
        internal string Gesture => _gesture;
        internal bool HasSpeechArticulation => _hasSpeechArticulation;
        internal bool IsSpeaking => _isSpeaking;

        internal void SetExpression(string emotion)
        {
            _emotion = string.IsNullOrWhiteSpace(emotion) ? "neutral" : emotion.Trim().ToLowerInvariant();
        }

        internal void SetGesture(string gesture, float durationSec)
        {
            _gesture = string.IsNullOrWhiteSpace(gesture) ? "Idle" : gesture.Trim();
            _gestureRemaining = Mathf.Clamp(durationSec, 0f, 60f);
        }

        internal void SetSpeechArticulationFrame(string frameJson)
        {
            if (string.IsNullOrWhiteSpace(frameJson) || frameJson.Length > 1024)
            {
                _speechDamper.ClearTarget();
                _speechArticulationExpiry = 0f;
                return;
            }
            try
            {
                var p = JsonUtility.FromJson<MobileSpeechArticulationPayload>(frameJson);
                var frame = new SpeechArticulationFrame
                {
                    JawOpen = p.jo,
                    MouthClose = p.mc,
                    MouthFunnel = p.mf,
                    MouthPucker = p.mp,
                    MouthRollLower = p.mrl,
                    MouthRollUpper = p.mru,
                    MouthPress = p.mpr,
                    MouthStretch = p.mst,
                    MouthSmile = p.msm,
                    MouthLowerDown = p.mld,
                    MouthUpperUp = p.muu,
                    MouthShrugUpper = p.msu,
                    TongueOut = p.to,
                    BrowInnerUp = p.biu,
                    BrowOuterUp = p.bou,
                    CheekSquint = p.cs,
                    BreathInhale = p.br,
                    SyllableStress = p.ss,
                    AudioRms = p.rms,
                    Aa = p.aa,
                    Ih = p.ih,
                    Ou = p.ou,
                    Ee = p.ee,
                    Oh = p.oh
                };
                frame.ClampAll();
                if (frame.IsNearZero())
                {
                    _speechDamper.ClearTarget();
                    _speechArticulationExpiry = 0f;
                }
                else
                {
                    _speechDamper.SetTarget(in frame);
                    _speechArticulationExpiry = 0.35f;
                    _hasSpeechArticulation = true;
                    _activeViseme = null;
                    _visemeWeight = 0f;
                }
            }
            catch (Exception)
            {
                _speechDamper.ClearTarget();
                _speechArticulationExpiry = 0f;
            }
        }

        internal void SetViseme(string vowel, float weight)
        {
            if (_hasSpeechArticulation && _speechArticulationExpiry > 0f) return;
            _activeViseme = string.IsNullOrWhiteSpace(vowel) ? null : vowel.Trim().ToLowerInvariant();
            _visemeWeight = Mathf.Clamp01(weight);
        }

        internal void SetSpeaking(bool speaking)
        {
            _isSpeaking = speaking;
            if (!speaking)
            {
                _speechDamper.ClearTarget();
                _speechArticulationExpiry = 0f;
                _activeViseme = null;
                _visemeWeight = 0f;
            }
        }

        internal void SetListening(bool listening, float intensity)
        {
            _isListening = listening;
        }

        internal void SetThinking(bool thinking)
        {
            _isThinking = thinking;
        }

        internal void SetLiveliness(string preset)
        {
            string p = (preset ?? "natural").Trim().ToLowerInvariant();
            _livelinessScale = p == "calm" ? 0.5f : (p == "expressive" ? 1.45f : 1.0f);
        }

        internal void SetLookAtTarget(float normX, float normY, bool active)
        {
            _lookAtNorm = new Vector2(Mathf.Clamp(normX, -1f, 1f), Mathf.Clamp(normY, -1f, 1f));
            _lookAtActive = active;
        }

        internal void SetLookAtInternal(Vector2 norm, bool active)
        {
            _lookAtNorm = norm;
            _lookAtActive = active;
        }

        internal void TickGestureTimer(float dt)
        {
            if (_gestureRemaining > 0f)
            {
                _gestureRemaining = Mathf.Max(0f, _gestureRemaining - dt);
                if (_gestureRemaining <= 0f)
                {
                    _gesture = "Idle";
                }
            }
        }

        internal void ResetOnVrmDispose()
        {
            _speechDamper.Reset();
            _hasSpeechArticulation = false;
            _speechArticulationExpiry = 0f;
            _activeViseme = null;
            _visemeWeight = 0f;
        }

        internal void UpdateHeadSdfShaderGlobals()
        {
            Transform headBone = _host.HeadBone;
            if (headBone == null) return;
            Shader.SetGlobalVector(HeadForwardWsId, headBone.forward);
            Shader.SetGlobalVector(HeadRightWsId, headBone.right);
            Shader.SetGlobalVector(HeadUpWsId, headBone.up);

            float happy = string.Equals(_emotion, "happy", StringComparison.OrdinalIgnoreCase) ? 0.9f : 0f;
            float angry = string.Equals(_emotion, "angry", StringComparison.OrdinalIgnoreCase) ? 0.9f : 0f;
            float sad = string.Equals(_emotion, "sad", StringComparison.OrdinalIgnoreCase) ? 0.9f : 0f;
            float surprised = string.Equals(_emotion, "surprised", StringComparison.OrdinalIgnoreCase) ? 0.9f : 0f;
            FaceMicroDetailWeights target = FaceMicroDetailEvaluator.EvaluateRaw(
                0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
                happy, angry, sad, surprised, 0f, 0f);
            _smoothedMicroDetailWeights = FaceMicroDetailEvaluator.DampToward(
                _smoothedMicroDetailWeights, target.ToVector4(), Time.deltaTime);
            Shader.SetGlobalVector(MiyukiCharacterShaderGlobals.ShaderIdFaceMicroDetailWeights, _smoothedMicroDetailWeights);
        }

        internal void UpdateProceduralIdleAndHeadLook(float dt)
        {
            float t = Time.time;
            if (_host.HumanoidBones.TryGetValue(HumanBodyBones.Chest, out Transform chest) &&
                _host.RestLocalRotations.TryGetValue(HumanBodyBones.Chest, out Quaternion chestRest))
            {
                float breath = _host.StageEnv.ComputeChestBreathDegrees(dt, t, _livelinessScale);
                chest.localRotation = Quaternion.Slerp(chest.localRotation, chestRest * Quaternion.Euler(breath, 0f, 0f), dt * 6f);
            }

            Transform headBone = _host.HeadBone;
            if (headBone != null)
            {
                float yaw = _lookAtActive ? Mathf.Clamp(_lookAtNorm.x * 24f, -28f, 28f) : Mathf.Sin(t * 0.62f) * 3.5f * _livelinessScale;
                float pitch = _lookAtActive ? Mathf.Clamp(-_lookAtNorm.y * 16f, -20f, 20f) : Mathf.Sin(t * 0.91f) * 1.8f * _livelinessScale;
                float roll = 0f;
                if (_isThinking)
                {
                    pitch -= 6f;
                    roll = 7f;
                }
                else if (_isListening)
                {
                    pitch += Mathf.Sin(t * 3.2f) * 2.5f;
                    roll = -4f;
                }
                else if (_gesture.Equals("Nod", StringComparison.OrdinalIgnoreCase))
                {
                    pitch += Mathf.Sin(t * 9.0f) * 10f;
                }
                Quaternion target = _host.HeadRestLocalRot * Quaternion.Euler(pitch, yaw, roll);
                headBone.localRotation = Quaternion.Slerp(headBone.localRotation, target, dt * 8f);
            }
        }

        internal void UpdateFacialExpressions(float dt)
        {
            var expr = _host.ActiveVrm?.Runtime?.Expression;
            if (expr == null) return;

            // Smooth blink timer
            _blinkTimer -= dt;
            if (_blinkTimer <= 0f && !_isBlinking)
            {
                _isBlinking = true;
                _blinkPhase = 0f;
            }
            float blinkWeight = 0f;
            if (_isBlinking)
            {
                _blinkPhase += dt * 7.5f;
                blinkWeight = Mathf.Sin(Mathf.Clamp01(_blinkPhase) * Mathf.PI);
                if (_blinkPhase >= 1f)
                {
                    _isBlinking = false;
                    _blinkTimer = UnityEngine.Random.Range(2.4f, 5.2f);
                    blinkWeight = 0f;
                }
            }
            expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.blink), blinkWeight);

            // Active emotion
            ExpressionPreset activePreset = MapEmotionPreset(_emotion);
            for (int i = 0; i < EmotionPresets.Length; i++)
            {
                ExpressionPreset p = EmotionPresets[i];
                float targetW = (p == activePreset && p != ExpressionPreset.neutral) ? 0.85f : 0f;
                expr.SetWeight(ExpressionKey.CreateFromPreset(p), targetW);
            }

            // Active lip-sync viseme (U8 damped multi-vowel + prosody articulation takes priority when active)
            if (_speechArticulationExpiry > 0f)
            {
                _speechArticulationExpiry = Mathf.Max(0f, _speechArticulationExpiry - dt);
                if (_speechArticulationExpiry <= 0f)
                {
                    _speechDamper.ClearTarget();
                }
            }

            if (_hasSpeechArticulation)
            {
                SpeechArticulationFrame rawArt = _speechDamper.Step(dt);
                bool isAsmrWhisper = _host.IsAsmrHeadRest;
                SpeechArticulationFrame scaledArt = SpeechArticulationFrame.ScaleForProfile(in rawArt, _host.ResolvedRenderProfile, isAsmrWhisper, _emotion);
                _lastScaledSpeechFrame = scaledArt;
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.aa), scaledArt.Aa);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.ih), scaledArt.Ih);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.ou), scaledArt.Ou);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.ee), scaledArt.Ee);
                expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.oh), scaledArt.Oh);
                bool negativeMood = string.Equals(_emotion, "angry", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(_emotion, "sad", StringComparison.OrdinalIgnoreCase);
                float peakBrow = Mathf.Max(scaledArt.BrowInnerUp, scaledArt.BrowOuterUp);
                if (activePreset != ExpressionPreset.surprised && !negativeMood && !isAsmrWhisper && peakBrow > 0.02f &&
                    !_host.IsSevereThermalTier)
                {
                    float browBoost = Mathf.Min(0.16f, peakBrow * 0.38f);
                    expr.SetWeight(ExpressionKey.CreateFromPreset(ExpressionPreset.surprised), browBoost);
                }
                if (_speechArticulationExpiry <= 0f && rawArt.IsNearZero())
                {
                    _hasSpeechArticulation = false;
                    _lastScaledSpeechFrame = default;
                    _activeViseme = null;
                    _visemeWeight = 0f;
                }
            }
            else
            {
                _lastScaledSpeechFrame = default;
                ExpressionPreset? activeVisemePreset = MapVisemePreset(_activeViseme);
                for (int i = 0; i < VisemePresets.Length; i++)
                {
                    ExpressionPreset vp = VisemePresets[i];
                    float w = (activeVisemePreset.HasValue && activeVisemePreset.Value == vp) ? _visemeWeight : 0f;
                    if (!activeVisemePreset.HasValue && _isSpeaking && vp == ExpressionPreset.aa)
                    {
                        w = Mathf.Abs(Mathf.Sin(Time.time * 13.5f)) * 0.45f;
                    }
                    expr.SetWeight(ExpressionKey.CreateFromPreset(vp), w);
                }
            }

            bool speechOwns = _hasSpeechArticulation || _isSpeaking;

            // Overlay U5 live webcam/camera ARKit-52 facial weights with 120 ms U8 speech dominance arbitration
            if (_host.LivePoseAndVrma.IsLivePoseActive && !_host.LivePoseAndVrma.IsVrmaActive)
            {
                _host.LivePoseAndVrma.ApplyLivePoseFacialArbitration(expr, dt, speechOwns, in _lastScaledSpeechFrame);
            }

            // Overlay optional VRMA facial expression weights when a VRMA dance is playing
            if (_host.LivePoseAndVrma.IsVrmaActive)
            {
                _host.LivePoseAndVrma.ApplyVrmaFacialOverlay(expr, speechOwns);
            }
        }

        internal static bool IsVisemePreset(ExpressionPreset preset)
        {
            return preset == ExpressionPreset.aa || preset == ExpressionPreset.ih ||
                   preset == ExpressionPreset.ou || preset == ExpressionPreset.ee ||
                   preset == ExpressionPreset.oh;
        }

        private static ExpressionPreset MapEmotionPreset(string emotion)
        {
            switch (emotion)
            {
                case "happy": return ExpressionPreset.happy;
                case "angry": return ExpressionPreset.angry;
                case "sad": return ExpressionPreset.sad;
                case "relaxed": return ExpressionPreset.relaxed;
                case "surprised": return ExpressionPreset.surprised;
                default: return ExpressionPreset.neutral;
            }
        }

        private static ExpressionPreset? MapVisemePreset(string vowel)
        {
            switch (vowel)
            {
                case "aa": return ExpressionPreset.aa;
                case "ih": return ExpressionPreset.ih;
                case "ou": return ExpressionPreset.ou;
                case "ee": return ExpressionPreset.ee;
                case "oh": return ExpressionPreset.oh;
                default: return null;
            }
        }
    }
}
