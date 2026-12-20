using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Normalized scaling multipliers for the 3 Interaction Liveliness presets (Calm / Natural / Expressive).
    /// </summary>
    public readonly struct InteractionLivelinessProfile
    {
        public readonly string Id;
        public readonly float IdleAmplitude;
        public readonly float SpeechBeatScale;
        public readonly float SaccadeScale;
        public readonly float SpringOmegaScale;
        public readonly float CursorReturnSeconds;

        private InteractionLivelinessProfile(
            string id,
            float idleAmplitude,
            float speechBeatScale,
            float saccadeScale,
            float springOmegaScale,
            float cursorReturnSeconds)
        {
            Id = id;
            IdleAmplitude = idleAmplitude;
            SpeechBeatScale = speechBeatScale;
            SaccadeScale = saccadeScale;
            SpringOmegaScale = springOmegaScale;
            CursorReturnSeconds = cursorReturnSeconds;
        }

        public static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "natural";
            ReadOnlySpan<char> trimmed = raw.AsSpan().Trim();
            if (trimmed.Equals("calm".AsSpan(), StringComparison.OrdinalIgnoreCase)) return "calm";
            if (trimmed.Equals("expressive".AsSpan(), StringComparison.OrdinalIgnoreCase)) return "expressive";
            return "natural";
        }

        public static InteractionLivelinessProfile ForPreset(string raw)
        {
            switch (Normalize(raw))
            {
                case "calm":
                    return new InteractionLivelinessProfile("calm", 0.65f, 0.60f, 0.65f, 0.85f, 4.2f);
                case "expressive":
                    return new InteractionLivelinessProfile("expressive", 1.35f, 1.35f, 1.30f, 1.15f, 2.5f);
                case "natural":
                default:
                    return new InteractionLivelinessProfile("natural", 1.0f, 1.0f, 1.0f, 1.0f, 3.2f);
            }
        }
    }

    /// <summary>
    /// Critically-damped second-order exponential quaternion spring solver for smooth,
    /// velocity-preserving skeletal bone transitions when gestures are blended or interrupted.
    /// </summary>
    public sealed class QuaternionSpringDamper
    {
        private readonly Dictionary<string, SpringBoneState> _states =
            new Dictionary<string, SpringBoneState>(StringComparer.OrdinalIgnoreCase);

        private sealed class SpringBoneState
        {
            public Quaternion Value = Quaternion.identity;
            public Quaternion Derivative = new Quaternion(0f, 0f, 0f, 0f);
            public bool Initialized;
        }

        public void Reset()
        {
            _states.Clear();
        }

        public Quaternion Step(string boneKey, Quaternion target, float smoothTimeSeconds, float dt)
        {
            if (string.IsNullOrEmpty(boneKey)) return NormalizeSafe(target);

            Quaternion safeTarget = NormalizeSafe(target);
            float clampedDt = (!float.IsNaN(dt) && !float.IsInfinity(dt)) ? Mathf.Clamp(dt, 0f, 0.1f) : 0f;
            float safeSmooth = Mathf.Max(0.015f, smoothTimeSeconds);

            if (!_states.TryGetValue(boneKey, out SpringBoneState state) || !state.Initialized)
            {
                state ??= new SpringBoneState();
                state.Value = safeTarget;
                state.Derivative = new Quaternion(0f, 0f, 0f, 0f);
                state.Initialized = true;
                _states[boneKey] = state;
                return safeTarget;
            }

            if (clampedDt <= 1e-6f)
            {
                return state.Value;
            }

            state.Value = SmoothDampQuaternion(state.Value, safeTarget, ref state.Derivative, safeSmooth, clampedDt);
            return state.Value;
        }

        public Vector3 GetAngularVelocityProxy(string boneKey)
        {
            if (string.IsNullOrEmpty(boneKey) || !_states.TryGetValue(boneKey, out SpringBoneState state))
            {
                return Vector3.zero;
            }
            return new Vector3(state.Derivative.x, state.Derivative.y, state.Derivative.z);
        }

        /// <summary>
        /// SmoothDamp over unit quaternion manifold with shortest-arc hemisphere alignment.
        /// </summary>
        public static Quaternion SmoothDampQuaternion(
            Quaternion current,
            Quaternion target,
            ref Quaternion deriv,
            float smoothTime,
            float dt)
        {
            if (dt <= 1e-6f) return NormalizeSafe(current);

            Quaternion qCur = NormalizeSafe(current);
            Quaternion qTgt = NormalizeSafe(target);

            float dot = Quaternion.Dot(qCur, qTgt);
            float mult = dot > 0f ? 1f : -1f;
            qTgt.x *= mult;
            qTgt.y *= mult;
            qTgt.z *= mult;
            qTgt.w *= mult;

            float x = Mathf.SmoothDamp(qCur.x, qTgt.x, ref deriv.x, smoothTime, Mathf.Infinity, dt);
            float y = Mathf.SmoothDamp(qCur.y, qTgt.y, ref deriv.y, smoothTime, Mathf.Infinity, dt);
            float z = Mathf.SmoothDamp(qCur.z, qTgt.z, ref deriv.z, smoothTime, Mathf.Infinity, dt);
            float w = Mathf.SmoothDamp(qCur.w, qTgt.w, ref deriv.w, smoothTime, Mathf.Infinity, dt);

            float dotDeriv = x * deriv.x + y * deriv.y + z * deriv.z + w * deriv.w;
            float invNorm = 1f / Mathf.Max(1e-6f, Mathf.Sqrt(x * x + y * y + z * z + w * w));
            deriv.x = (deriv.x - x * dotDeriv * invNorm * invNorm) * invNorm;
            deriv.y = (deriv.y - y * dotDeriv * invNorm * invNorm) * invNorm;
            deriv.z = (deriv.z - z * dotDeriv * invNorm * invNorm) * invNorm;
            deriv.w = (deriv.w - w * dotDeriv * invNorm * invNorm) * invNorm;

            return new Quaternion(x * invNorm, y * invNorm, z * invNorm, w * invNorm);
        }

        private static Quaternion NormalizeSafe(Quaternion q)
        {
            if (float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) || float.IsNaN(q.w))
            {
                return Quaternion.identity;
            }
            float mag = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            if (mag < 1e-6f) return Quaternion.identity;
            float inv = 1f / mag;
            return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
        }
    }

    /// <summary>
    /// Computes continuous Layer 0/1 organic motion deltas (multi-harmonic idle, breathing,
    /// listening nods, conversational speech beats, thinking tilt, headpat stroke lean,
    /// and overlay window-drag inertial sway).
    /// </summary>
    public sealed class OrganicLayerEvaluator
    {
        private Vector2 _smoothedDragVelocity;
        private Vector2 _smoothedStrokeDelta;
        private float _speechEnvelope;
        private float _listeningEnvelope;
        private float _thinkingEnvelope;
        private float _headpatEnvelope;

        public void Reset()
        {
            _smoothedDragVelocity = Vector2.zero;
            _smoothedStrokeDelta = Vector2.zero;
            _speechEnvelope = 0f;
            _listeningEnvelope = 0f;
            _thinkingEnvelope = 0f;
            _headpatEnvelope = 0f;
        }

        public void StepInputs(
            float dt,
            bool isSpeaking,
            bool isListening,
            float listeningIntensity,
            bool isThinking,
            bool isHeadpatStroking,
            Vector2 strokeDeltaNorm,
            Vector2 windowDragVelocityPxPerSec)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            float envLerp = 1f - Mathf.Exp(-8f * safeDt);
            _speechEnvelope = Mathf.Lerp(_speechEnvelope, isSpeaking ? 1f : 0f, envLerp);
            _listeningEnvelope = Mathf.Lerp(_listeningEnvelope, isListening ? Mathf.Clamp01(listeningIntensity) : 0f, envLerp);
            _thinkingEnvelope = Mathf.Lerp(_thinkingEnvelope, isThinking ? 1f : 0f, envLerp);
            _headpatEnvelope = Mathf.Lerp(_headpatEnvelope, isHeadpatStroking ? 1f : 0f, 1f - Mathf.Exp(-10f * safeDt));

            float velLerp = 1f - Mathf.Exp(-11f * safeDt);
            _smoothedDragVelocity = Vector2.Lerp(_smoothedDragVelocity, windowDragVelocityPxPerSec, velLerp);
            _smoothedStrokeDelta = Vector2.Lerp(_smoothedStrokeDelta, strokeDeltaNorm, velLerp);
        }

        /// <summary>
        /// Returns character-space additive Euler offset in radians (x=pitch, y=yaw, z=roll)
        /// for a given humanoid bone to layer over the base/gesture animation.
        /// </summary>
        public Vector3 EvaluateAdditiveEulerRad(
            string boneName,
            float elapsedTime,
            float idleScale,
            float speechBeatScale,
            bool isNeutralGesture)
        {
            if (string.IsNullOrEmpty(boneName)) return Vector3.zero;

            float t = elapsedTime;
            // Irrational frequency ratios prevent visible idle loop repetition
            float h1 = Mathf.Sin(t * 0.85f);
            float h2 = Mathf.Sin(t * 1.375f + 0.7f);
            float h3 = Mathf.Sin(t * 2.05f - 0.4f);
            float breath = (Mathf.Sin(t * 1.76f) * 0.015f + Mathf.Sin(t * 3.52f + 0.5f) * 0.003f) * idleScale;

            float dragRoll = Mathf.Clamp(-_smoothedDragVelocity.x / 1800f, -0.09f, 0.09f);
            float dragPitch = Mathf.Clamp(_smoothedDragVelocity.y / 2000f, -0.06f, 0.06f);

            float speakBeat = _speechEnvelope * speechBeatScale;
            float speakFast = Mathf.Sin(t * 5.2f) * speakBeat;
            float speakMed = Mathf.Sin(t * 3.1f + 0.6f) * speakBeat;

            float listenNod = _listeningEnvelope > 0.01f
                ? (Mathf.Sin(t * 3.8f) * 0.032f + 0.018f) * _listeningEnvelope
                : 0f;

            Vector3 delta = Vector3.zero;
            if (string.Equals(boneName, "hips", StringComparison.OrdinalIgnoreCase))
            {
                delta.y += (h1 * 0.008f + h2 * 0.004f) * idleScale;
                delta.z += (h1 * 0.010f + h3 * 0.003f) * idleScale + dragRoll * 0.5f;
                delta.x += dragPitch * 0.35f;
            }
            else if (string.Equals(boneName, "spine", StringComparison.OrdinalIgnoreCase))
            {
                delta.x += breath * 0.45f + dragPitch * 0.5f;
                delta.z += (h1 * 0.006f - h2 * 0.003f) * idleScale + dragRoll * 0.65f;
                delta.y += speakMed * 0.012f;
            }
            else if (string.Equals(boneName, "chest", StringComparison.OrdinalIgnoreCase))
            {
                delta.x += breath + speakMed * 0.010f;
                delta.z += dragRoll * 0.35f;
            }
            else if (string.Equals(boneName, "upperchest", StringComparison.OrdinalIgnoreCase))
            {
                delta.x += breath * 0.8f;
            }
            else if (string.Equals(boneName, "neck", StringComparison.OrdinalIgnoreCase))
            {
                delta.x += -breath * 0.25f + listenNod * 0.45f + _thinkingEnvelope * 0.025f + _headpatEnvelope * 0.04f;
                delta.y += speakFast * 0.014f + _thinkingEnvelope * -0.035f;
                delta.z += (_listeningEnvelope * 0.045f) + (_headpatEnvelope * Mathf.Clamp(_smoothedStrokeDelta.x * 0.4f, -0.08f, 0.08f));
            }
            else if (string.Equals(boneName, "head", StringComparison.OrdinalIgnoreCase))
            {
                if (isNeutralGesture)
                {
                    delta.y += (h1 * 0.024f + h2 * 0.010f) * idleScale;
                    delta.z += (Mathf.Cos(t * 0.72f) * 0.016f) * idleScale;
                }
                delta.x += -breath * 0.35f + listenNod * 0.85f + speakFast * 0.024f + _thinkingEnvelope * -0.045f + _headpatEnvelope * (0.065f + Mathf.Sin(t * 4.5f) * 0.025f);
                delta.y += speakMed * 0.018f + _thinkingEnvelope * -0.055f;
                delta.z += (_listeningEnvelope * 0.065f) + _thinkingEnvelope * 0.055f + (_headpatEnvelope * (Mathf.Sin(t * 5.8f) * 0.045f + Mathf.Clamp(_smoothedStrokeDelta.x * 0.75f, -0.14f, 0.14f)));
            }
            else if (string.Equals(boneName, "leftshoulder", StringComparison.OrdinalIgnoreCase))
            {
                delta.z += -breath * 0.35f;
            }
            else if (string.Equals(boneName, "rightshoulder", StringComparison.OrdinalIgnoreCase))
            {
                delta.z += breath * 0.35f;
            }
            else if (string.Equals(boneName, "leftupperarm", StringComparison.OrdinalIgnoreCase))
            {
                delta.z += breath * 0.75f - dragRoll * 0.55f;
                delta.x += speakMed * 0.015f;
            }
            else if (string.Equals(boneName, "rightupperarm", StringComparison.OrdinalIgnoreCase))
            {
                delta.z += -breath * 0.75f - dragRoll * 0.55f;
                delta.x += -speakMed * 0.015f;
            }
            else if (string.Equals(boneName, "lefthand", StringComparison.OrdinalIgnoreCase))
            {
                delta.z += breath * 0.3f - dragRoll * 0.4f + speakFast * 0.018f;
            }
            else if (string.Equals(boneName, "righthand", StringComparison.OrdinalIgnoreCase))
            {
                delta.z += -breath * 0.3f - dragRoll * 0.4f - speakFast * 0.018f;
            }

            return delta;
        }
    }

    /// <summary>
    /// Asymmetric viseme coarticulation damper (fast 40ms open attack, soft 85ms close release)
    /// so sequential vowels blend organically without jaw popping.
    /// </summary>
    public sealed class VisemeCoarticulationDamper
    {
        private readonly string[] _keys;
        private readonly Dictionary<string, float> _current = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _goal = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

        public VisemeCoarticulationDamper(IEnumerable<string> visemeKeys)
        {
            var list = new List<string>();
            if (visemeKeys != null)
            {
                foreach (string key in visemeKeys)
                {
                    if (!_goal.ContainsKey(key))
                    {
                        list.Add(key);
                        _current[key] = 0f;
                        _goal[key] = 0f;
                    }
                }
            }
            _keys = list.ToArray();
        }

        public void SetTarget(string activeVowel, float weight01)
        {
            float clamped = (!float.IsNaN(weight01) && !float.IsInfinity(weight01)) ? Mathf.Clamp01(weight01) : 0f;
            for (int i = 0; i < _keys.Length; i++)
            {
                string k = _keys[i];
                _goal[k] = (!string.IsNullOrEmpty(activeVowel) && string.Equals(k, activeVowel, StringComparison.OrdinalIgnoreCase))
                    ? clamped
                    : 0f;
            }
        }

        public void SetImmediate(string activeVowel, float weight01)
        {
            SetTarget(activeVowel, weight01);
            for (int i = 0; i < _keys.Length; i++)
            {
                string k = _keys[i];
                _current[k] = _goal[k];
            }
        }

        public void Step(float dt, Dictionary<string, float> outputWeights)
        {
            float safeDt = Mathf.Clamp(dt, 0f, 0.1f);
            float attackRate = 1f - Mathf.Exp(-safeDt / 0.040f);
            float releaseRate = 1f - Mathf.Exp(-safeDt / 0.085f);

            for (int i = 0; i < _keys.Length; i++)
            {
                string k = _keys[i];
                float cur = _current[k];
                float tgt = _goal[k];
                float alpha = tgt >= cur ? attackRate : releaseRate;
                float next = Mathf.Lerp(cur, tgt, alpha);
                if (next < 0.002f && tgt <= 0.001f) next = 0f;
                _current[k] = next;
                if (outputWeights != null) outputWeights[k] = next;
            }
        }
    }
}
