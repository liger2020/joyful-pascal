using System;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// Exact critically-damped spring SO(3) &amp; hips-translation pose inertializer (Orange Duck / Holden et al.).
    /// Produces C1-smooth, zero-pop transitions across discrete CPU Motion Matching database jumps
    /// with zero per-frame heap allocations and exact mathematical parity with
    /// <c>tests/golden/u7_motion_matching_depth_ik_vectors.json</c>.
    /// </summary>
    public sealed class PoseInertializer
    {
        private const float FourLn2 = 2.772588722239781f; // 4 * ln(2)

        private readonly Vector3[] _rotOffsetRad;
        private readonly Vector3[] _rotAngVelRad;
        private readonly Quaternion[] _lastOutputRot;
        private readonly Quaternion[] _prevOutputRot;
        private Vector3 _hipsOffset;
        private Vector3 _hipsVel;
        private Vector3 _lastOutputHips;
        private Vector3 _prevOutputHips;
        private float _lastDt = 1f / 30f;
        private bool _hasLastOutput;
        private bool _hasPrevOutput;
        private float _halfLifeSec = MotionMatchingConstants.DefaultInertializeHalfLifeSec;
        private float _lastResidualMaxDeg;

        public float HalfLifeSeconds
        {
            get => _halfLifeSec;
            set => _halfLifeSec = Mathf.Clamp(
                MotionMatchingConstants.SanitizeFinite(value, MotionMatchingConstants.DefaultInertializeHalfLifeSec),
                MotionMatchingConstants.MinInertializeHalfLifeSec,
                MotionMatchingConstants.MaxInertializeHalfLifeSec);
        }

        public float LastResidualMaxDeg => _lastResidualMaxDeg;
        public bool HasHistory => _hasLastOutput;

        public PoseInertializer(int boneCount = 0)
        {
            int count = boneCount > 0 ? boneCount : MotionMatchingConstants.BoneCount;
            _rotOffsetRad = new Vector3[count];
            _rotAngVelRad = new Vector3[count];
            _lastOutputRot = new Quaternion[count];
            _prevOutputRot = new Quaternion[count];
            Reset();
        }

        public void Reset()
        {
            for (int i = 0; i < _rotOffsetRad.Length; i++)
            {
                _rotOffsetRad[i] = Vector3.zero;
                _rotAngVelRad[i] = Vector3.zero;
                _lastOutputRot[i] = Quaternion.identity;
                _prevOutputRot[i] = Quaternion.identity;
            }
            _hipsOffset = Vector3.zero;
            _hipsVel = Vector3.zero;
            _lastOutputHips = Vector3.zero;
            _prevOutputHips = Vector3.zero;
            _hasLastOutput = false;
            _hasPrevOutput = false;
            _lastResidualMaxDeg = 0f;
        }

        /// <summary>
        /// Exact scalar critically-damped spring step toward zero:
        /// <c>y = 4 ln(2) / halfLife</c>, <c>j1 = v + x*y</c>, <c>x' = e^{-y dt}(x + j1*dt)</c>, <c>v' = e^{-y dt}(v - j1*y*dt)</c>.
        /// </summary>
        public static void DampSpringExact(ref float x, ref float v, float halfLife, float dt)
        {
            x = MotionMatchingConstants.SanitizeFinite(x, 0f);
            v = MotionMatchingConstants.SanitizeFinite(v, 0f);
            float safeDt = MotionMatchingConstants.SanitizeFinite(dt, 0f);
            float safeHl = MotionMatchingConstants.SanitizeFinite(halfLife, MotionMatchingConstants.DefaultInertializeHalfLifeSec);
            if (safeDt <= 0f) return;
            if (safeHl <= 1e-6f)
            {
                x = 0f;
                v = 0f;
                return;
            }

            float y = FourLn2 / safeHl;
            float eydt = Mathf.Exp(-y * safeDt);
            float j1 = v + x * y;
            x = eydt * (x + j1 * safeDt);
            v = eydt * (v - j1 * y * safeDt);
        }

        /// <summary>
        /// Exact 3D vector critically-damped spring step toward <see cref="Vector3.zero"/>.
        /// </summary>
        public static void DampSpringExact(ref Vector3 x, ref Vector3 v, float halfLife, float dt)
        {
            x = MotionMatchingConstants.SanitizeVector(x, Vector3.zero);
            v = MotionMatchingConstants.SanitizeVector(v, Vector3.zero);
            float safeDt = MotionMatchingConstants.SanitizeFinite(dt, 0f);
            float safeHl = MotionMatchingConstants.SanitizeFinite(halfLife, MotionMatchingConstants.DefaultInertializeHalfLifeSec);
            if (safeDt <= 0f) return;
            if (safeHl <= 1e-6f)
            {
                x = Vector3.zero;
                v = Vector3.zero;
                return;
            }

            float y = FourLn2 / safeHl;
            float eydt = Mathf.Exp(-y * safeDt);
            Vector3 j1 = v + x * y;
            x = eydt * (x + j1 * safeDt);
            v = eydt * (v - j1 * y * safeDt);
        }

        /// <summary>
        /// Computes the shortest-hemisphere SO(3) log map <c>axis * angleRad</c> of a quaternion.
        /// Guards NaN/Infinity/zero-norm inputs safely to Vector3.zero.
        /// </summary>
        public static Vector3 QuatToScaledAngleAxisRad(Quaternion q)
        {
            if (float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) || float.IsNaN(q.w) ||
                float.IsInfinity(q.x) || float.IsInfinity(q.y) || float.IsInfinity(q.z) || float.IsInfinity(q.w))
            {
                return Vector3.zero;
            }
            float magSq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            if (magSq < 1e-10f) return Vector3.zero;
            float invMag = 1f / Mathf.Sqrt(magSq);
            Quaternion n = new Quaternion(q.x * invMag, q.y * invMag, q.z * invMag, q.w * invMag);
            if (n.w < 0f)
            {
                n = new Quaternion(-n.x, -n.y, -n.z, -n.w);
            }
            float sinHalf = Mathf.Sqrt(n.x * n.x + n.y * n.y + n.z * n.z);
            if (sinHalf < 1e-6f) return Vector3.zero;
            float angleRad = 2f * Mathf.Atan2(sinHalf, Mathf.Clamp(n.w, -1f, 1f));
            return new Vector3(n.x / sinHalf, n.y / sinHalf, n.z / sinHalf) * angleRad;
        }

        /// <summary>
        /// Computes the SO(3) exponential map <c>exp(rotVecRad)</c> back to a unit quaternion.
        /// </summary>
        public static Quaternion ScaledAngleAxisRadToQuat(Vector3 rotVecRad)
        {
            float angleRad = rotVecRad.magnitude;
            if (angleRad < 1e-6f || float.IsNaN(angleRad) || float.IsInfinity(angleRad))
            {
                return Quaternion.identity;
            }
            float half = angleRad * 0.5f;
            float s = Mathf.Sin(half) / angleRad;
            return Quaternion.Normalize(new Quaternion(rotVecRad.x * s, rotVecRad.y * s, rotVecRad.z * s, Mathf.Cos(half)));
        }

        /// <summary>
        /// Captures exact C1-continuous rotation and hips translation inertialization offsets when jumping
        /// from the last rendered output pose to a newly matched database target pose:
        /// <c>offset = prevOut - target</c> and <c>offsetVel = prevOutVel - targetVel</c> (eliminating
        /// double-velocity overshoot when transitioning between moving clips).
        /// </summary>
        public void NotifyTransition(MotionPoseFrame nextTargetPose, float halfLifeSec = -1f, MotionPoseFrame nextTargetFollowUp = null)
        {
            if (nextTargetPose == null || !_hasLastOutput) return;
            if (halfLifeSec > 0f) HalfLifeSeconds = halfLifeSec;

            float invDt = _hasPrevOutput && _lastDt > 1e-4f ? (1f / _lastDt) : 0f;
            Vector3 srcHipsVel = _hasPrevOutput ? Vector3.ClampMagnitude((_lastOutputHips - _prevOutputHips) * invDt, 4f) : Vector3.zero;
            Vector3 dstHipsVel = nextTargetFollowUp != null
                ? Vector3.ClampMagnitude((nextTargetFollowUp.HipsOffset - nextTargetPose.HipsOffset) * MotionMatchingConstants.SampleRateHz, 4f)
                : Vector3.zero;
            _hipsOffset = Vector3.ClampMagnitude(_lastOutputHips - nextTargetPose.HipsOffset, 0.35f);
            _hipsVel = srcHipsVel - dstHipsVel;

            int count = Mathf.Min(_rotOffsetRad.Length, nextTargetPose.BoneDeltaRotations.Length);
            for (int i = 0; i < count; i++)
            {
                Quaternion qTarget = Quaternion.Normalize(nextTargetPose.BoneDeltaRotations[i]);
                Quaternion qDiff = _lastOutputRot[i] * Quaternion.Inverse(qTarget);
                _rotOffsetRad[i] = QuatToScaledAngleAxisRad(qDiff);

                Vector3 srcAngVel = Vector3.zero;
                if (_hasPrevOutput && invDt > 0f)
                {
                    Quaternion qStep = _lastOutputRot[i] * Quaternion.Inverse(_prevOutputRot[i]);
                    srcAngVel = Vector3.ClampMagnitude(QuatToScaledAngleAxisRad(qStep) * invDt, 10.0f);
                }

                Vector3 dstAngVel = Vector3.zero;
                if (nextTargetFollowUp != null && i < nextTargetFollowUp.BoneDeltaRotations.Length)
                {
                    Quaternion qNext = Quaternion.Normalize(nextTargetFollowUp.BoneDeltaRotations[i]);
                    dstAngVel = Vector3.ClampMagnitude(QuatToScaledAngleAxisRad(qNext * Quaternion.Inverse(qTarget)) * MotionMatchingConstants.SampleRateHz, 10.0f);
                }

                _rotAngVelRad[i] = Vector3.ClampMagnitude(srcAngVel - dstAngVel, 10.0f);
            }
        }

        /// <summary>
        /// Advances the critically-damped inertializer by <paramref name="dt"/> and writes the smooth
        /// composite bone rotations and hips offset into caller-provided buffers (zero allocations).
        /// </summary>
        public void Evaluate(
            float dt,
            MotionPoseFrame targetPose,
            Quaternion[] outRotations,
            out Vector3 outHipsOffset)
        {
            outHipsOffset = Vector3.zero;
            if (targetPose == null || outRotations == null) return;

            float safeDt = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(dt, 0f), 0f, 0.1f);
            DampSpringExact(ref _hipsOffset, ref _hipsVel, _halfLifeSec, safeDt);
            outHipsOffset = targetPose.HipsOffset + _hipsOffset;

            float maxResidualRad = 0f;
            int count = Mathf.Min(_rotOffsetRad.Length, Mathf.Min(outRotations.Length, targetPose.BoneDeltaRotations.Length));
            for (int i = 0; i < count; i++)
            {
                DampSpringExact(ref _rotOffsetRad[i], ref _rotAngVelRad[i], _halfLifeSec, safeDt);
                float mag = _rotOffsetRad[i].magnitude;
                if (mag > maxResidualRad) maxResidualRad = mag;

                Quaternion qOffset = ScaledAngleAxisRadToQuat(_rotOffsetRad[i]);
                Quaternion qTarget = Quaternion.Normalize(targetPose.BoneDeltaRotations[i]);
                Quaternion qOut = Quaternion.Normalize(qOffset * qTarget);
                outRotations[i] = qOut;

                if (_hasLastOutput)
                {
                    _prevOutputRot[i] = _lastOutputRot[i];
                }
                _lastOutputRot[i] = qOut;
            }

            if (_hasLastOutput)
            {
                _prevOutputHips = _lastOutputHips;
                _hasPrevOutput = true;
            }
            _lastOutputHips = outHipsOffset;
            _hasLastOutput = true;
            if (safeDt > 1e-4f) _lastDt = safeDt;
            _lastResidualMaxDeg = maxResidualRad * Mathf.Rad2Deg;
        }
    }
}
