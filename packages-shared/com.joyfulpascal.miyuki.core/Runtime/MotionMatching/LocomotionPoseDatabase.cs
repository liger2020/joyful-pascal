using System;
using System.Collections.Generic;
using UnityEngine;

namespace JoyfulPascal.Miyuki.Core
{
    /// <summary>
    /// CPU-only 30 Hz locomotion pose database and 24-dim feature extractor for #40 (U7).
    /// Synthesizes a complete, anatomically clean Miyuki locomotion bank (Idle, Walk-Start,
    /// Slow/Normal/Brisk Walk, Turn-In-Place L/R, Pivot 90/180, Stop-L/R, StandUp/SitDown)
    /// in &lt; 0.5 MB CPU RAM (0 MB GPU VRAM) and supports ingesting runtime <see cref="VrmaMotionClip"/>
    /// locomotion clips via <see cref="IngestVrmaClip"/>.
    /// </summary>
    public sealed class LocomotionPoseDatabase
    {
        private const float FootStanceHalfWidth = 0.088f;

        private readonly List<MotionPoseFrame> _frames = new List<MotionPoseFrame>(768);
        private readonly List<float> _rawFeatures = new List<float>(768 * MotionMatchingConstants.FeatureDim);
        private readonly MotionFeatureKdTree _kdTree = new MotionFeatureKdTree(MotionMatchingConstants.FeatureDim, MotionMatchingConstants.FeatureWeights);
        private int _clipCount;
        private bool _kdTreeDirty = true;

        public int FrameCount => _frames.Count;
        public int ClipCount => _clipCount;
        public MotionFeatureKdTree KdTree
        {
            get
            {
                EnsureIndexBuilt();
                return _kdTree;
            }
        }

        public int EstimatedCpuBytes
        {
            get
            {
                // ~260 bytes per MotionPoseFrame (14 Quaternions + scalars) + raw feature floats + KD-tree
                int framesBytes = _frames.Count * (MotionMatchingConstants.BoneCount * 16 + 76);
                int featuresBytes = _rawFeatures.Count * sizeof(float);
                return framesBytes + featuresBytes + _kdTree.EstimatedCpuBytes;
            }
        }

        public MotionPoseFrame GetFrame(int index)
        {
            if (_frames.Count == 0) return null;
            return _frames[Mathf.Clamp(index, 0, _frames.Count - 1)];
        }

        /// <summary>
        /// Builds the canonical deterministic 30 Hz locomotion bank covering all 13 core locomotion archetypes.
        /// </summary>
        public static LocomotionPoseDatabase BuildDefaultMiyukiBank()
        {
            var db = new LocomotionPoseDatabase();
            db.AddSynthesizedArchetype(LocomotionActionTag.Idle, durationSec: 1.4f, loop: true, startSpeed: 0f, endSpeed: 0f, yawRateDeg: 0f, strideScale: 0f);
            db.AddSynthesizedArchetype(LocomotionActionTag.WalkStart, durationSec: 0.70f, loop: false, startSpeed: 0.08f, endSpeed: 0.88f, yawRateDeg: 0f, strideScale: 0.85f);
            db.AddSynthesizedArchetype(LocomotionActionTag.WalkSlow, durationSec: 1.50f, loop: true, startSpeed: 0.48f, endSpeed: 0.48f, yawRateDeg: 0f, strideScale: 0.62f);
            db.AddSynthesizedArchetype(LocomotionActionTag.WalkNormal, durationSec: 1.18f, loop: true, startSpeed: 0.88f, endSpeed: 0.88f, yawRateDeg: 0f, strideScale: 1.00f);
            db.AddSynthesizedArchetype(LocomotionActionTag.WalkBrisk, durationSec: 0.96f, loop: true, startSpeed: 1.28f, endSpeed: 1.28f, yawRateDeg: 0f, strideScale: 1.22f);
            db.AddSynthesizedArchetype(LocomotionActionTag.TurnLeft, durationSec: 0.90f, loop: true, startSpeed: 0.05f, endSpeed: 0.05f, yawRateDeg: -145f, strideScale: 0.25f);
            db.AddSynthesizedArchetype(LocomotionActionTag.TurnRight, durationSec: 0.90f, loop: true, startSpeed: 0.05f, endSpeed: 0.05f, yawRateDeg: 145f, strideScale: 0.25f);
            db.AddSynthesizedArchetype(LocomotionActionTag.Pivot90, durationSec: 0.80f, loop: false, startSpeed: 0.65f, endSpeed: 0.75f, yawRateDeg: 112f, strideScale: 0.78f);
            db.AddSynthesizedArchetype(LocomotionActionTag.Pivot180, durationSec: 1.00f, loop: false, startSpeed: 0.55f, endSpeed: 0.65f, yawRateDeg: -175f, strideScale: 0.72f);
            db.AddSynthesizedArchetype(LocomotionActionTag.StopLeft, durationSec: 0.60f, loop: false, startSpeed: 0.78f, endSpeed: 0.0f, yawRateDeg: 0f, strideScale: 0.55f, phaseOffsetRad: 0f);
            db.AddSynthesizedArchetype(LocomotionActionTag.StopRight, durationSec: 0.60f, loop: false, startSpeed: 0.78f, endSpeed: 0.0f, yawRateDeg: 0f, strideScale: 0.55f, phaseOffsetRad: Mathf.PI);
            db.AddSynthesizedArchetype(LocomotionActionTag.StandUp, durationSec: 0.60f, loop: false, startSpeed: 0.12f, endSpeed: 0.35f, yawRateDeg: 0f, strideScale: 0.28f);
            db.AddSynthesizedArchetype(LocomotionActionTag.SitDown, durationSec: 0.60f, loop: false, startSpeed: 0.25f, endSpeed: 0.0f, yawRateDeg: 0f, strideScale: 0.20f);
            db.EnsureIndexBuilt();
            return db;
        }

        /// <summary>
        /// Ingests an arbitrary runtime <see cref="VrmaMotionClip"/> at 30 Hz into the CPU pose database
        /// and marks the KD-tree for immediate rebuild.
        /// </summary>
        public int IngestVrmaClip(
            VrmaMotionClip clip,
            LocomotionActionTag tag = LocomotionActionTag.CustomVrma,
            float nominalSpeedMps = 0.85f,
            float nominalYawRateDegPerSec = 0f,
            bool loop = true)
        {
            if (clip == null || clip.DurationSeconds <= 0.05f) return 0;

            float safeSpeed = Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(nominalSpeedMps, 0.85f), 0f, 3.0f);
            float safeYawRad = Mathf.Deg2Rad * Mathf.Clamp(MotionMatchingConstants.SanitizeFinite(nominalYawRateDegPerSec, 0f), -360f, 360f);
            float duration = Mathf.Clamp(clip.DurationSeconds, 0.1f, 30.0f);
            int numFrames = Mathf.Max(4, Mathf.RoundToInt(duration * MotionMatchingConstants.SampleRateHz));

            int clipId = _clipCount++;
            int startIdx = _frames.Count;
            var boneRots = new Dictionary<HumanBodyBones, Quaternion>(64);
            var exprs = new Dictionary<string, float>(16);
            float[] featBuf = new float[MotionMatchingConstants.FeatureDim];

            for (int f = 0; f < numFrames; f++)
            {
                float t = (f / (float)numFrames) * duration;
                clip.EvaluateAtTime(t, 0.944f, out Vector3 hipsOffset, boneRots, exprs);

                var frame = new MotionPoseFrame
                {
                    ClipId = clipId,
                    FrameInClip = f,
                    NextFrameIndex = (f + 1 < numFrames) ? (startIdx + f + 1) : (loop ? startIdx : startIdx + f),
                    Tag = tag,
                    IsAbsoluteTPoseBasis = true,
                    HipsOffset = MotionMatchingConstants.SanitizeVector(hipsOffset, Vector3.zero),
                    LocalRootVelocity = new Vector3(0f, 0f, safeSpeed),
                    LocalYawRateRadPerSec = safeYawRad
                };

                for (int b = 0; b < MotionMatchingConstants.BoneCount; b++)
                {
                    HumanBodyBones boneId = MotionMatchingConstants.LocomotionBones[b];
                    if (boneRots.TryGetValue(boneId, out Quaternion q) &&
                        !float.IsNaN(q.x) && !float.IsNaN(q.y) && !float.IsNaN(q.z) && !float.IsNaN(q.w))
                    {
                        frame.BoneDeltaRotations[b] = Quaternion.Normalize(q);
                    }
                    else
                    {
                        frame.BoneDeltaRotations[b] = Quaternion.identity;
                    }
                }

                // Derive smooth phase-coupled foot contacts from leg swing angles in the VRMA pose
                float leftSwing = EstimateLegForwardSwing(frame.BoneDeltaRotations[3]);
                float rightSwing = EstimateLegForwardSwing(frame.BoneDeltaRotations[6]);
                float strideAmp = safeSpeed > 0.1f ? 0.24f : 0.04f;
                frame.LeftFootLocalPos = new Vector3(-FootStanceHalfWidth, Mathf.Max(0f, -leftSwing * 0.06f), leftSwing * strideAmp);
                frame.RightFootLocalPos = new Vector3(FootStanceHalfWidth, Mathf.Max(0f, -rightSwing * 0.06f), rightSwing * strideAmp);
                frame.LeftFootContact01 = (safeSpeed < 0.08f || leftSwing >= -0.05f) ? 1f : 0f;
                frame.RightFootContact01 = (safeSpeed < 0.08f || rightSwing >= -0.05f) ? 1f : 0f;
                frame.LeftFootZVelocity = (1f - frame.LeftFootContact01) * safeSpeed * 1.1f;
                frame.RightFootZVelocity = (1f - frame.RightFootContact01) * safeSpeed * 1.1f;

                FillFeatureVector(featBuf, safeSpeed, safeYawRad, frame);
                _frames.Add(frame);
                for (int d = 0; d < MotionMatchingConstants.FeatureDim; d++) _rawFeatures.Add(featBuf[d]);
            }

            _kdTreeDirty = true;
            EnsureIndexBuilt();
            return numFrames;
        }

        /// <summary>
        /// Appends a custom pre-sampled 30 Hz locomotion sequence directly into the pose database
        /// and rebuilds the static KD-tree (used by procedural builders and deterministic unit tests).
        /// </summary>
        public int AddCustomPoseClip(IReadOnlyList<MotionPoseFrame> customFrames, bool loop = true)
        {
            if (customFrames == null || customFrames.Count == 0) return 0;
            int clipId = _clipCount++;
            int startIdx = _frames.Count;
            int count = customFrames.Count;
            float[] featBuf = new float[MotionMatchingConstants.FeatureDim];

            for (int f = 0; f < count; f++)
            {
                MotionPoseFrame src = customFrames[f] ?? new MotionPoseFrame();
                src.ClipId = clipId;
                src.FrameInClip = f;
                src.NextFrameIndex = (f + 1 < count) ? (startIdx + f + 1) : (loop ? startIdx : startIdx + f);
                float speed = new Vector2(src.LocalRootVelocity.x, src.LocalRootVelocity.z).magnitude;
                FillFeatureVector(featBuf, speed, src.LocalYawRateRadPerSec, src);
                _frames.Add(src);
                for (int d = 0; d < MotionMatchingConstants.FeatureDim; d++) _rawFeatures.Add(featBuf[d]);
            }

            _kdTreeDirty = true;
            EnsureIndexBuilt();
            return count;
        }

        public void EnsureIndexBuilt()
        {
            if (!_kdTreeDirty) return;
            _kdTreeDirty = false;
            _kdTree.Build(_rawFeatures.ToArray(), _frames.Count);
        }

        /// <summary>
        /// Zero-GC query builder filling a 24-dim feature vector from desired trajectory lookahead
        /// (at +0.20s, +0.40s, +0.60s in character-local space) and current foot/velocity state.
        /// </summary>
        public static void BuildQueryFeature(
            float[] dst24,
            Vector2 trajPos020,
            Vector2 trajPos040,
            Vector2 trajPos060,
            Vector2 trajDir020,
            Vector2 trajDir040,
            Vector2 trajDir060,
            Vector2 localVelXZ,
            Vector3 leftFootLocalPos,
            Vector3 rightFootLocalPos,
            float leftFootZVel,
            float rightFootZVel,
            float leftContact01,
            float rightContact01)
        {
            if (dst24 == null || dst24.Length < MotionMatchingConstants.FeatureDim) return;
            dst24[0] = trajPos020.x; dst24[1] = trajPos020.y;
            dst24[2] = trajPos040.x; dst24[3] = trajPos040.y;
            dst24[4] = trajPos060.x; dst24[5] = trajPos060.y;
            dst24[6] = trajDir020.x; dst24[7] = trajDir020.y;
            dst24[8] = trajDir040.x; dst24[9] = trajDir040.y;
            dst24[10] = trajDir060.x; dst24[11] = trajDir060.y;
            dst24[12] = localVelXZ.x; dst24[13] = localVelXZ.y;
            dst24[14] = leftFootLocalPos.x; dst24[15] = leftFootLocalPos.y; dst24[16] = leftFootLocalPos.z;
            dst24[17] = rightFootLocalPos.x; dst24[18] = rightFootLocalPos.y; dst24[19] = rightFootLocalPos.z;
            dst24[20] = leftFootZVel; dst24[21] = rightFootZVel;
            dst24[22] = Mathf.Clamp01(leftContact01);
            dst24[23] = Mathf.Clamp01(rightContact01);
        }

        private void AddSynthesizedArchetype(
            LocomotionActionTag tag,
            float durationSec,
            bool loop,
            float startSpeed,
            float endSpeed,
            float yawRateDeg,
            float strideScale,
            float phaseOffsetRad = 0f)
        {
            int clipId = _clipCount++;
            int startIdx = _frames.Count;
            int numFrames = Mathf.Max(8, Mathf.RoundToInt(durationSec * MotionMatchingConstants.SampleRateHz));
            float yawRateRad = yawRateDeg * Mathf.Deg2Rad;
            float[] featBuf = new float[MotionMatchingConstants.FeatureDim];

            for (int f = 0; f < numFrames; f++)
            {
                float u = numFrames > 1 ? (f / (float)(loop ? numFrames : (numFrames - 1))) : 0f;
                float speed = Mathf.Lerp(startSpeed, endSpeed, u);
                float phase = phaseOffsetRad + u * Mathf.PI * 2f;
                float s = Mathf.Sin(phase);
                float c = Mathf.Cos(phase);
                float w = Mathf.Clamp01(strideScale * (tag == LocomotionActionTag.StopLeft || tag == LocomotionActionTag.StopRight ? (1f - u) : 1f));

                var frame = new MotionPoseFrame
                {
                    ClipId = clipId,
                    FrameInClip = f,
                    NextFrameIndex = (f + 1 < numFrames) ? (startIdx + f + 1) : (loop ? startIdx : startIdx + f),
                    Tag = tag,
                    LocalRootVelocity = new Vector3(0f, 0f, speed),
                    LocalYawRateRadPerSec = yawRateRad
                };

                // Hips bob & subtle lateral shift (gentle stand-up crouch curve on StandUp/SitDown)
                float crouchY = 0f;
                if (tag == LocomotionActionTag.StandUp) crouchY = -0.10f * (1f - u) * (1f - u);
                else if (tag == LocomotionActionTag.SitDown) crouchY = -0.10f * u * u;

                float breath = Mathf.Sin(phase) * 0.004f;
                float bob = (Mathf.Abs(s) * 0.016f - 0.010f) * w + crouchY + breath * (1f - w);
                float swayX = s * 0.015f * w;
                frame.HipsOffset = new Vector3(swayX, bob, 0f);

                float turnBank = Mathf.Clamp(yawRateDeg / 180f, -1f, 1f);
                float leanFwd = Mathf.Clamp(speed * 3.0f, 0f, 4.5f) + (tag == LocomotionActionTag.StandUp ? 8f * (1f - u) : 0f);

                // 0: Hips, 1: Spine, 2: UpperChest
                frame.BoneDeltaRotations[0] = Quaternion.Euler(0f, -s * 5.2f * w + turnBank * 4f, s * 2.1f * w - turnBank * 2.5f);
                frame.BoneDeltaRotations[1] = Quaternion.Euler(leanFwd, s * 3.8f * w + turnBank * 5f, -s * 1.4f * w);
                frame.BoneDeltaRotations[2] = Quaternion.Euler(leanFwd * 0.5f, s * 4.2f * w + turnBank * 6f, 0f);

                // Legs: 3..5 Left (Upper, Lower, Foot), 6..8 Right (Upper, Lower, Foot)
                // Use C-infinity smooth raised-cosine knee bend (0.5 + 0.5*c)^2 to eliminate C0 dead-stop kinks
                float leftKneeEnv = (0.5f + 0.5f * c);
                leftKneeEnv *= leftKneeEnv;
                float rightKneeEnv = (0.5f - 0.5f * c);
                rightKneeEnv *= rightKneeEnv;
                float thighAmp = 23f * w;
                float kneeAmp = 37f * w;
                float crouchKnee = Mathf.Abs(crouchY) * 260f;
                float leftThigh = -s * thighAmp - crouchKnee * 0.45f;
                float rightThigh = s * thighAmp - crouchKnee * 0.45f;
                float leftKnee = leftKneeEnv * kneeAmp + 4.5f * w + crouchKnee;
                float rightKnee = rightKneeEnv * kneeAmp + 4.5f * w + crouchKnee;
                float leftAnkle = -leftThigh * 0.30f - leftKnee * 0.28f;
                float rightAnkle = -rightThigh * 0.30f - rightKnee * 0.28f;

                frame.BoneDeltaRotations[3] = Quaternion.Euler(leftThigh, turnBank * 6f * leftKneeEnv, -1.5f * w);
                frame.BoneDeltaRotations[4] = Quaternion.Euler(leftKnee, 0f, 0f);
                frame.BoneDeltaRotations[5] = Quaternion.Euler(leftAnkle, 0f, 0f);
                frame.BoneDeltaRotations[6] = Quaternion.Euler(rightThigh, turnBank * 6f * rightKneeEnv, 1.5f * w);
                frame.BoneDeltaRotations[7] = Quaternion.Euler(rightKnee, 0f, 0f);
                frame.BoneDeltaRotations[8] = Quaternion.Euler(rightAnkle, 0f, 0f);

                // Arms: 9..10 Left, 11..12 Right (natural counter-swing, smooth elbow flexion)
                float armAmp = 16.5f * w;
                float leftElbowEnv = (0.5f - 0.5f * s);
                leftElbowEnv *= leftElbowEnv;
                float rightElbowEnv = (0.5f + 0.5f * s);
                rightElbowEnv *= rightElbowEnv;
                frame.BoneDeltaRotations[9] = Quaternion.Euler(s * armAmp, 0f, -7.5f * w - 3.5f * (1f - w));
                frame.BoneDeltaRotations[10] = Quaternion.Euler(-15f * w - leftElbowEnv * 9f * w - 6f * (1f - w), 0f, 0f);
                frame.BoneDeltaRotations[11] = Quaternion.Euler(-s * armAmp, 0f, 7.5f * w + 3.5f * (1f - w));
                frame.BoneDeltaRotations[12] = Quaternion.Euler(-15f * w - rightElbowEnv * 9f * w - 6f * (1f - w), 0f, 0f);

                // 13: Head (subtle gaze lead into turn)
                frame.BoneDeltaRotations[13] = Quaternion.Euler(-leanFwd * 0.35f, turnBank * 10f, -turnBank * 2.5f);

                // Foot local kinematics & smooth contact windows (double support on Idle/StandUp/SitDown)
                bool lowSpeed = speed < 0.08f && Mathf.Abs(yawRateDeg) < 15f;
                float halfStride = 0.22f * w;
                float leftLift = lowSpeed ? 0f : Mathf.Max(0f, c) * 0.075f * w;
                float rightLift = lowSpeed ? 0f : Mathf.Max(0f, -c) * 0.075f * w;
                frame.LeftFootLocalPos = new Vector3(-FootStanceHalfWidth, leftLift, s * halfStride);
                frame.RightFootLocalPos = new Vector3(FootStanceHalfWidth, rightLift, -s * halfStride);
                frame.LeftFootContact01 = lowSpeed ? 1f : Mathf.Clamp01(1f - Mathf.Max(0f, c) * 2.4f);
                frame.RightFootContact01 = lowSpeed ? 1f : Mathf.Clamp01(1f - Mathf.Max(0f, -c) * 2.4f);
                frame.LeftFootZVelocity = lowSpeed ? 0f : (c * speed * 1.15f);
                frame.RightFootZVelocity = lowSpeed ? 0f : (-c * speed * 1.15f);

                FillFeatureVector(featBuf, speed, yawRateRad, frame);
                _frames.Add(frame);
                for (int d = 0; d < MotionMatchingConstants.FeatureDim; d++) _rawFeatures.Add(featBuf[d]);
            }
            _kdTreeDirty = true;
        }

        private static void FillFeatureVector(float[] dst, float speed, float yawRateRad, MotionPoseFrame frame)
        {
            Vector2 p0 = PredictLocalTrajectoryPos(speed, yawRateRad, 0.20f);
            Vector2 p1 = PredictLocalTrajectoryPos(speed, yawRateRad, 0.40f);
            Vector2 p2 = PredictLocalTrajectoryPos(speed, yawRateRad, 0.60f);
            Vector2 d0 = PredictLocalFacingDir(yawRateRad, 0.20f);
            Vector2 d1 = PredictLocalFacingDir(yawRateRad, 0.40f);
            Vector2 d2 = PredictLocalFacingDir(yawRateRad, 0.60f);

            BuildQueryFeature(
                dst,
                p0, p1, p2,
                d0, d1, d2,
                new Vector2(frame.LocalRootVelocity.x, frame.LocalRootVelocity.z),
                frame.LeftFootLocalPos,
                frame.RightFootLocalPos,
                frame.LeftFootZVelocity,
                frame.RightFootZVelocity,
                frame.LeftFootContact01,
                frame.RightFootContact01);
        }

        public static Vector2 PredictLocalTrajectoryPos(float speed, float yawRateRad, float horizonSec)
        {
            if (Mathf.Abs(yawRateRad) < 1e-4f)
            {
                return new Vector2(0f, speed * horizonSec);
            }
            float theta = yawRateRad * horizonSec;
            float r = speed / yawRateRad;
            return new Vector2(r * (1f - Mathf.Cos(theta)), r * Mathf.Sin(theta));
        }

        public static Vector2 PredictLocalFacingDir(float yawRateRad, float horizonSec)
        {
            float theta = yawRateRad * horizonSec;
            return new Vector2(Mathf.Sin(theta), Mathf.Cos(theta));
        }

        private static float EstimateLegForwardSwing(Quaternion upperLegDelta)
        {
            Vector3 fwd = upperLegDelta * Vector3.down;
            return Mathf.Clamp(fwd.z * 2.2f, -1f, 1f);
        }
    }
}
