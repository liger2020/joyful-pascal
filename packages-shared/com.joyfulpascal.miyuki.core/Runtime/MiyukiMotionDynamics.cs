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
        private float _breathRateHzOverride;
        private float _entrainBreathPhaseRad;

        /// <summary>
        /// Feature #17 (C6): Optional chest breathing entrainment override in Hz.
        /// Values &lt;= 0 keep the exact legacy 1.76 rad/s breathing curve unchanged.
        /// </summary>
        public float BreathRateHzOverride
        {
            get => _breathRateHzOverride;
            set
            {
                if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
                {
                    _breathRateHzOverride = 0f;
                    return;
                }
                _breathRateHzOverride = Mathf.Clamp(value, 0.05f, 0.40f);
            }
        }

        public void Reset()
        {
            _smoothedDragVelocity = Vector2.zero;
            _smoothedStrokeDelta = Vector2.zero;
            _speechEnvelope = 0f;
            _listeningEnvelope = 0f;
            _thinkingEnvelope = 0f;
            _headpatEnvelope = 0f;
            _breathRateHzOverride = 0f;
            _entrainBreathPhaseRad = 0f;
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
            if (_breathRateHzOverride > 0f)
            {
                _entrainBreathPhaseRad += (2f * Mathf.PI * _breathRateHzOverride) * safeDt;
                const float twoPi = Mathf.PI * 2f;
                if (_entrainBreathPhaseRad >= twoPi)
                {
                    _entrainBreathPhaseRad %= twoPi;
                }
            }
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
            float breathPhase = _breathRateHzOverride > 0f ? _entrainBreathPhaseRad : (t * 1.76f);
            float breath = (Mathf.Sin(breathPhase) * 0.015f + Mathf.Sin(breathPhase * 2f + 0.5f) * 0.003f) * idleScale;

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

    /// <summary>
    /// Zero-GC C1-continuous 60+ fps spline evaluators for upsampling 30 fps dance tracks
    /// (VMD linear mocap tracks and built-in 30 fps GLB dance tracks) without floor overshoot
    /// or spin unwind.
    /// </summary>
    public static class MotionSplineMath
    {
        private const float MaxNeighborSpanSec = 1.50f;
        private const float MaxSquadJumpDeg = 95f;
        private const float MinSquadMotionDeg = 0.02f;

        /// <summary>
        /// Fritsch-Carlson monotone cubic Hermite interpolation on [t1, t2] with u in [0, 1].
        /// Guarantees C1 smoothness on smooth motion and strictly zero overshoot at peaks,
        /// valleys, and flat floor-contact holds.
        /// </summary>
        public static float EvaluateMonotoneHermite(
            float p0, float p1, float p2, float p3,
            float t0, float t1, float t2, float t3,
            float u)
        {
            float uc = Mathf.Clamp01(u);
            if (uc <= 0f) return p1;
            if (uc >= 1f) return p2;

            float h1 = t2 - t1;
            if (h1 <= 1e-5f || h1 > MaxNeighborSpanSec)
            {
                return Mathf.Lerp(p1, p2, uc);
            }

            float d1 = (p2 - p1) / h1;
            if (Mathf.Abs(d1) < 1e-7f)
            {
                return p1;
            }

            float h0 = t1 - t0;
            float h2 = t3 - t2;

            float m1 = ComputeMonotoneSlope(
                hasNeighbor: h0 > 1e-5f && h0 <= MaxNeighborSpanSec,
                dNeighbor: h0 > 1e-5f ? (p1 - p0) / h0 : 0f,
                dSpan: d1,
                hNeighbor: h0,
                hSpan: h1);

            float m2 = ComputeMonotoneSlope(
                hasNeighbor: h2 > 1e-5f && h2 <= MaxNeighborSpanSec,
                dNeighbor: h2 > 1e-5f ? (p3 - p2) / h2 : 0f,
                dSpan: d1,
                hNeighbor: h2,
                hSpan: h1);

            // Fritsch-Carlson monotonicity clamp: alpha^2 + beta^2 <= 9
            float alpha = m1 / d1;
            float beta = m2 / d1;
            float rSq = alpha * alpha + beta * beta;
            if (rSq > 9f)
            {
                float tau = 3f / Mathf.Sqrt(rSq);
                m1 = tau * alpha * d1;
                m2 = tau * beta * d1;
            }

            float u2 = uc * uc;
            float u3 = u2 * uc;
            float h00 = 2f * u3 - 3f * u2 + 1f;
            float h10 = u3 - 2f * u2 + uc;
            float h01 = -2f * u3 + 3f * u2;
            float h11 = u3 - u2;

            return h00 * p1 + h10 * (h1 * m1) + h01 * p2 + h11 * (h1 * m2);
        }

        public static Vector3 EvaluateMonotoneHermiteVec3(
            Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
            float t0, float t1, float t2, float t3,
            float u)
        {
            return new Vector3(
                EvaluateMonotoneHermite(p0.x, p1.x, p2.x, p3.x, t0, t1, t2, t3, u),
                EvaluateMonotoneHermite(p0.y, p1.y, p2.y, p3.y, t0, t1, t2, t3, u),
                EvaluateMonotoneHermite(p0.z, p1.z, p2.z, p3.z, t0, t1, t2, t3, u));
        }

        private static float ComputeMonotoneSlope(bool hasNeighbor, float dNeighbor, float dSpan, float hNeighbor, float hSpan)
        {
            if (!hasNeighbor)
            {
                return dSpan;
            }
            // Zero tangent at extrema or transitions out of/into flat holds -> zero overshoot
            if ((dNeighbor <= 0f && dSpan >= 0f) || (dNeighbor >= 0f && dSpan <= 0f))
            {
                return 0f;
            }
            // Weighted harmonic mean (Brodlie / Fritsch-Butland) handles non-uniform intervals cleanly
            float w1 = 2f * hSpan + hNeighbor;
            float w2 = hSpan + 2f * hNeighbor;
            return (w1 + w2) / (w1 / dNeighbor + w2 / dSpan);
        }

        /// <summary>
        /// Hemisphere-aligned Cubic Spherical Quadrangle (Squad) interpolation on [t1, t2] with u in [0, 1].
        /// Produces C1-continuous angular velocity across 30 fps keyframes at 60/120+ fps while
        /// gracefully clamping across cuts and static holds.
        /// </summary>
        public static Quaternion EvaluateCubicSquad(
            Quaternion q0, Quaternion q1, Quaternion q2, Quaternion q3,
            float t0, float t1, float t2, float t3,
            float u)
        {
            float uc = Mathf.Clamp01(u);
            Quaternion n1 = NormalizeSafe(q1);
            Quaternion n2 = AlignHemisphere(n1, NormalizeSafe(q2));
            if (uc <= 0f) return n1;
            if (uc >= 1f) return n2;

            float dt12 = t2 - t1;
            if (dt12 <= 1e-5f || dt12 > MaxNeighborSpanSec)
            {
                return Quaternion.Slerp(n1, n2, uc);
            }

            float spanDeg = Quaternion.Angle(n1, n2);
            if (spanDeg < MinSquadMotionDeg || spanDeg > MaxSquadJumpDeg)
            {
                return Quaternion.Slerp(n1, n2, uc);
            }

            Quaternion n0 = AlignHemisphere(n1, NormalizeSafe(q0));
            Quaternion n3 = AlignHemisphere(n2, NormalizeSafe(q3));

            float dt01 = t1 - t0;
            float dt23 = t3 - t2;

            Quaternion s1 = ComputeSquadInnerPoint(n0, n1, n2, dt01, dt12, isStartEndpoint: true);
            Quaternion s2 = ComputeSquadInnerPoint(n1, n2, n3, dt12, dt23, isStartEndpoint: false);

            Quaternion slerpMain = Quaternion.Slerp(n1, n2, uc);
            Quaternion slerpInner = Quaternion.Slerp(s1, s2, uc);
            float h = 2f * uc * (1f - uc);
            return NormalizeSafe(Quaternion.Slerp(slerpMain, slerpInner, h));
        }

        private static Quaternion ComputeSquadInnerPoint(
            Quaternion qPrev,
            Quaternion qCur,
            Quaternion qNext,
            float dtPrev,
            float dtNext,
            bool isStartEndpoint)
        {
            if (dtPrev <= 1e-5f || dtNext <= 1e-5f || dtPrev > MaxNeighborSpanSec || dtNext > MaxNeighborSpanSec)
            {
                return qCur;
            }

            float angPrev = Quaternion.Angle(qPrev, qCur);
            float angNext = Quaternion.Angle(qCur, qNext);
            if (angPrev < MinSquadMotionDeg || angNext < MinSquadMotionDeg ||
                angPrev > MaxSquadJumpDeg || angNext > MaxSquadJumpDeg)
            {
                return qCur;
            }

            Quaternion invCur = Quaternion.Inverse(qCur);
            Vector3 logPrev = QuatLog(AlignPositiveW(invCur * qPrev));
            Vector3 logNext = QuatLog(AlignPositiveW(invCur * qNext));

            float dtTotal = dtPrev + dtNext;
            float wPrev = dtNext / dtTotal;
            float wNext = dtPrev / dtTotal;

            // Desired forward tangent vector scaled to the active segment span (dtNext for start, dtPrev for end)
            float activeDt = isStartEndpoint ? dtNext : dtPrev;
            Vector3 vel = activeDt * (wPrev * (-logPrev / dtPrev) + wNext * (logNext / dtNext));

            // For start endpoint (q1): log(q1^-1 * s1) = 0.5 * (vel - logNext)
            // For end endpoint (q2):   log(q2^-1 * s2) = 0.5 * (-logPrev - vel)
            Vector3 logInner = isStartEndpoint
                ? 0.5f * (vel - logNext)
                : 0.5f * (-logPrev - vel);

            // Guard against excessive overshoot on sharply asymmetric time steps
            float activeMag = isStartEndpoint ? logNext.magnitude : logPrev.magnitude;
            float maxInnerMag = 0.38f * Mathf.Min(Mathf.Max(logPrev.magnitude, logNext.magnitude), activeMag * 1.35f);
            float innerMag = logInner.magnitude;
            if (innerMag > maxInnerMag && innerMag > 1e-6f)
            {
                logInner *= (maxInnerMag / innerMag);
            }

            return NormalizeSafe(qCur * QuatExp(logInner));
        }

        private static Quaternion AlignHemisphere(Quaternion reference, Quaternion q)
        {
            if (Quaternion.Dot(reference, q) < 0f)
            {
                return new Quaternion(-q.x, -q.y, -q.z, -q.w);
            }
            return q;
        }

        private static Quaternion AlignPositiveW(Quaternion q)
        {
            if (q.w < 0f)
            {
                return new Quaternion(-q.x, -q.y, -q.z, -q.w);
            }
            return q;
        }

        private static Vector3 QuatLog(Quaternion q)
        {
            float sinHalf = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z);
            if (sinHalf < 1e-6f) return Vector3.zero;
            float halfAngle = Mathf.Atan2(sinHalf, Mathf.Clamp(q.w, -1f, 1f));
            float k = halfAngle / sinHalf;
            return new Vector3(q.x * k, q.y * k, q.z * k);
        }

        private static Quaternion QuatExp(Vector3 v)
        {
            float halfAngle = v.magnitude;
            if (halfAngle < 1e-6f) return Quaternion.identity;
            float s = Mathf.Sin(halfAngle) / halfAngle;
            return NormalizeSafe(new Quaternion(v.x * s, v.y * s, v.z * s, Mathf.Cos(halfAngle)));
        }

        private static Quaternion NormalizeSafe(Quaternion q)
        {
            if (!float.IsFinite(q.x) || !float.IsFinite(q.y) || !float.IsFinite(q.z) || !float.IsFinite(q.w))
            {
                return Quaternion.identity;
            }
            float magSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (magSq < 1e-8f) return Quaternion.identity;
            float inv = 1f / Mathf.Sqrt(magSq);
            return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
        }
    }

    /// <summary>
    /// Zero-GC adaptive-cutoff One-Euro filter for silky-smooth 60+ fps external dance playback
    /// (.vmd / .vrma). Attenuates low-speed 30 fps quantization jitter while automatically raising
    /// cutoff frequency during fast K-pop choreography hits and spins so motion stays crisp and on-beat.
    /// </summary>
    public sealed class DancePoseOneEuroFilter
    {
        private const int MaxBoneSlots = 64;
        private const int MaxVectorSlots = 8; // 0:Hips, 1:LeftAnkleIk, 2:RightAnkleIk, 3:LeftToeIk, 4:RightToeIk, 5:RootPos
        private const int MaxAuxRotSlots = 6; // 0:RootRot, 1:LeftAnkleIkRot, 2:RightAnkleIkRot, 3:LeftToeIkRot, 4:RightToeIkRot

        public const int SlotHips = 0;
        public const int SlotLeftAnkleIk = 1;
        public const int SlotRightAnkleIk = 2;
        public const int SlotLeftToeIk = 3;
        public const int SlotRightToeIk = 4;
        public const int SlotRootPos = 5;

        public const int AuxRotRoot = 0;
        public const int AuxRotLeftAnkleIk = 1;
        public const int AuxRotRightAnkleIk = 2;
        public const int AuxRotLeftToeIk = 3;
        public const int AuxRotRightToeIk = 4;

        private readonly bool[] _boneInit = new bool[MaxBoneSlots];
        private readonly Quaternion[] _boneVal = new Quaternion[MaxBoneSlots];
        private readonly float[] _boneSpeed = new float[MaxBoneSlots];

        private readonly bool[] _vecInit = new bool[MaxVectorSlots];
        private readonly Vector3[] _vecVal = new Vector3[MaxVectorSlots];
        private readonly float[] _vecSpeed = new float[MaxVectorSlots];

        private readonly bool[] _auxRotInit = new bool[MaxAuxRotSlots];
        private readonly Quaternion[] _auxRotVal = new Quaternion[MaxAuxRotSlots];
        private readonly float[] _auxRotSpeed = new float[MaxAuxRotSlots];

        public float BoneMinCutoffHz { get; set; } = 7.5f;
        public float BoneBeta { get; set; } = 0.085f;
        public float PosMinCutoffHz { get; set; } = 8.5f;
        public float PosBeta { get; set; } = 0.55f;
        public float DerivCutoffHz { get; set; } = 1.5f;

        public void Reset()
        {
            Array.Clear(_boneInit, 0, _boneInit.Length);
            Array.Clear(_vecInit, 0, _vecInit.Length);
            Array.Clear(_auxRotInit, 0, _auxRotInit.Length);
        }

        public void ClearPositionSlot(int slot)
        {
            if (slot >= 0 && slot < MaxVectorSlots)
            {
                _vecInit[slot] = false;
                _vecSpeed[slot] = 0f;
            }
        }

        public void ClearAuxRotationSlot(int slot)
        {
            if (slot >= 0 && slot < MaxAuxRotSlots)
            {
                _auxRotInit[slot] = false;
                _auxRotSpeed[slot] = 0f;
            }
        }

        public Quaternion StepBone(HumanBodyBones bone, Quaternion target, float dt)
        {
            int idx = (int)bone;
            if (idx < 0 || idx >= MaxBoneSlots) return NormalizeSafe(target);
            return StepQuaternionSlot(_boneInit, _boneVal, _boneSpeed, idx, target, dt);
        }

        public Quaternion StepAuxRotation(int slot, Quaternion target, float dt)
        {
            if (slot < 0 || slot >= MaxAuxRotSlots) return NormalizeSafe(target);
            return StepQuaternionSlot(_auxRotInit, _auxRotVal, _auxRotSpeed, slot, target, dt);
        }

        public Vector3 StepPosition(int slot, Vector3 target, float dt)
        {
            if (slot < 0 || slot >= MaxVectorSlots) return target;
            if (!float.IsFinite(target.x) || !float.IsFinite(target.y) || !float.IsFinite(target.z))
            {
                return _vecInit[slot] ? _vecVal[slot] : Vector3.zero;
            }
            if (!_vecInit[slot] || dt <= 1e-5f || dt > 0.1f)
            {
                _vecInit[slot] = true;
                _vecVal[slot] = target;
                _vecSpeed[slot] = 0f;
                return target;
            }

            Vector3 prev = _vecVal[slot];
            float dist = Vector3.Distance(prev, target);
            if (dist > 0.45f)
            {
                // Snap on intentional teleport/cut
                _vecVal[slot] = target;
                _vecSpeed[slot] = 0f;
                return target;
            }

            float rawSpeed = dist / dt;
            float alphaD = ComputeAlpha(dt, DerivCutoffHz);
            float filtSpeed = Mathf.Lerp(_vecSpeed[slot], rawSpeed, alphaD);
            _vecSpeed[slot] = filtSpeed;

            float cutoff = Mathf.Max(0.5f, PosMinCutoffHz) + Mathf.Max(0f, PosBeta) * filtSpeed;
            float alpha = ComputeAlpha(dt, cutoff);
            Vector3 next = Vector3.Lerp(prev, target, alpha);
            _vecVal[slot] = next;
            return next;
        }

        private Quaternion StepQuaternionSlot(
            bool[] initArr,
            Quaternion[] valArr,
            float[] speedArr,
            int idx,
            Quaternion target,
            float dt)
        {
            Quaternion safeTarget = NormalizeSafe(target);
            if (!initArr[idx] || dt <= 1e-5f || dt > 0.1f)
            {
                initArr[idx] = true;
                valArr[idx] = safeTarget;
                speedArr[idx] = 0f;
                return safeTarget;
            }

            Quaternion prev = valArr[idx];
            if (Quaternion.Dot(prev, safeTarget) < 0f)
            {
                safeTarget = new Quaternion(-safeTarget.x, -safeTarget.y, -safeTarget.z, -safeTarget.w);
            }

            float angleDeg = Quaternion.Angle(prev, safeTarget);
            if (angleDeg > 110f)
            {
                valArr[idx] = safeTarget;
                speedArr[idx] = 0f;
                return safeTarget;
            }

            float rawSpeedDeg = angleDeg / dt;
            float alphaD = ComputeAlpha(dt, DerivCutoffHz);
            float filtSpeed = Mathf.Lerp(speedArr[idx], rawSpeedDeg, alphaD);
            speedArr[idx] = filtSpeed;

            float cutoff = Mathf.Max(0.5f, BoneMinCutoffHz) + Mathf.Max(0f, BoneBeta) * filtSpeed;
            float alpha = ComputeAlpha(dt, cutoff);
            Quaternion next = NormalizeSafe(Quaternion.Slerp(prev, safeTarget, alpha));
            valArr[idx] = next;
            return next;
        }

        private static float ComputeAlpha(float dt, float cutoffHz)
        {
            float tau = 1f / (2f * Mathf.PI * Mathf.Max(0.1f, cutoffHz));
            return Mathf.Clamp01(1f / (1f + tau / Mathf.Max(1e-5f, dt)));
        }

        private static Quaternion NormalizeSafe(Quaternion q)
        {
            if (!float.IsFinite(q.x) || !float.IsFinite(q.y) || !float.IsFinite(q.z) || !float.IsFinite(q.w))
            {
                return Quaternion.identity;
            }
            float magSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (magSq < 1e-8f) return Quaternion.identity;
            float inv = 1f / Mathf.Sqrt(magSq);
            return new Quaternion(q.x * inv, q.y * inv, q.z * inv, q.w * inv);
        }
    }
}
